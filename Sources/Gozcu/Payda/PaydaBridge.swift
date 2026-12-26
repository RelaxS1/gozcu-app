import AppKit
import Carbon.HIToolbox
import Combine
import GozcuCore

/// Gözcü ↔ Payda köprüsü: öndeki sohbeti izler, müşteri kartını getirir, kullanıcının KENDİ yazdıklarından
/// satış ipuçları toplar ve formu doldurur. Payda'ya yazma yalnız kullanıcı formu onaylayınca olur.
@MainActor
final class PaydaBridge: ObservableObject {
    enum CustomerState: Equatable {
        case idle, loading, notFound, found(PaydaCustomer), failed(String)
    }

    @Published var settings: PaydaSettings { didSet { if persists, settings != oldValue { settings.save() } } }
    /// Önizleme/sınama örneği kullanıcının kayıtlı ayarlarına ve sayaçlarına YAZMAZ.
    let persists: Bool
    @Published private(set) var signedInEmail: String?
    @Published private(set) var projects: [(id: String, name: String)] = []
    @Published private(set) var config: PaydaProjectConfig?
    @Published private(set) var riskThreshold = 4
    @Published private(set) var currentChat: ChatIdentity?
    @Published private(set) var customer: CustomerState = .idle
    @Published var busy = false
    @Published var message = ""
    @Published private(set) var rates: PaydaRates.Snapshot?

    // Ortak hazır metinler, hatırlatmalar, doldurulmadı sayacı, ses (PaydaSync.swift)
    @Published var snippets: [PaydaSnippet] = []
    @Published var snippetsAllowed = true
    @Published var snippetSuggestions: [PaydaSnippet] = []
    @Published var reminders: [PaydaReminder] = []
    @Published var unfilledPhones: [String] = []
    @Published var voiceAliases: [String]?
    @Published var voiceStatus = ""
    @Published var lastLiveRefresh: Date?
    var unfilled = UnfilledChats.load()
    var notifiedReminders = Set(UserDefaults.standard.stringArray(forKey: "paydaBildirilenHatirlatmalar") ?? [])
    var customerCursor: String?
    var lastReminderFetch = Date.distantPast
    var lastSnippetFetch = Date.distantPast
    var lastConfigFetch = Date.distantPast
    var lastOnDemand = Date.distantPast
    var lastProjectsFetch = Date.distantPast
    private var lastConfigError = ""
    var syncing = false
    var syncAgain = false
    var syncAgainFull = false
    /// Payda'daki ortak hazır metinler değişti (ya da ilk kez geldi).
    var onSnippetsChanged: (([PaydaSnippet]) -> Void)?
    var syncTimer: Timer?
    var suggestionWork: DispatchWorkItem?
    let notifier = PaydaNotifier()

    var client: PaydaClient
    private var tracker = ChatContextTracker()
    private var timer: Timer?
    private var activationObserver: NSObjectProtocol?
    private let chatReadQueue = DispatchQueue(label: "gozcu.payda.baslik", qos: .userInitiated)
    private var chatReadInFlight = false
    private var chatRevision = 0
    private var pendingChatRead = false
    private var customerTask: Task<Void, Never>?
    var customerCache: [String: (state: CustomerState, at: Date)] = [:]
    var onChatChanged: (() -> Void)?

    /// Liste işaretleri için numara başına Payda durumu (2 dk önbellek).
    struct ListEntry {
        let status: PaydaListStatus
        let lastRecordMs: Double?
        let fetchedAt: Date
    }
    @Published var listEntries: [String: ListEntry] = [:]
    private var listInFlight = Set<String>()
    private var projectRevision = 0

    init(preview: Bool = false) {
        let loaded = preview ? PaydaSettings() : PaydaSettings.load()
        persists = !preview
        settings = loaded
        if preview { unfilled = UnfilledChats(); notifiedReminders = [] }
        client = PaydaClient(environment: preview ? .emulator : loaded.environment)
        if !preview { Task { await refreshSession() } }
    }

    var chatApps: [String: String] {
        let demo = demoApps
        return demo.isEmpty ? ChatIdentityReader.defaultChatApps : ChatIdentityReader.defaultChatApps.merging(demo) { a, _ in a }
    }

    /// YALNIZ emülatörde ve `--payda-demo` ile: Safari'deki yerel test sohbetini sohbet uygulaması sayar
    /// (gerçek WhatsApp'a dokunmadan uçtan uca arayüz sınaması için). Kalıcı ayara yazılmaz.
    private var demoApps: [String: String] {
        CommandLine.arguments.contains("--payda-demo") && settings.environment == .emulator ? ["com.apple.Safari": "Safari (test)"] : [:]
    }

    private var demoMapping: PaydaAccountMapping? {
        demoApps.isEmpty ? nil : PaydaAccountMapping(bundleID: "com.apple.Safari", appName: "Safari (test)", titleContains: "wa-test", account: "Mia")
    }
    var isReady: Bool { signedInEmail != nil && config != nil }

    // MARK: - Tanı günlüğü (kişisel veri yazılmaz; numaralar maskeli)

    nonisolated static let logURL = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/Gozcu-payda.log")

    nonisolated static func log(_ line: String) {
        Raporlayici.shared.gunluk("payda", line)
        let data = Data("\(ISO8601DateFormatter().string(from: Date())) \(line)\n".utf8)
        if let handle = try? FileHandle(forWritingTo: logURL) {
            handle.seekToEndOfFile(); handle.write(data); try? handle.close()
        } else { try? data.write(to: logURL) }
    }

    static func mask(_ phone: String?) -> String { phone.map { PaydaPhone.mask($0, digits: 2) } ?? "yok" }

    // MARK: - Oturum ve proje

    func setEnvironment(_ environment: PaydaEnvironment) {
        guard environment != settings.environment else { return }
        settings.environment = environment
        settings.projectID = nil
        settings.projectName = nil
        client = PaydaClient(environment: environment)
        config = nil
        projects = []
        customerCache = [:]
        resetProjectData()
        Task { await refreshSession() }
    }

    func refreshSession() async {
        signedInEmail = await client.signedInEmail
        Self.log("oturum: \(settings.environment.rawValue) · \(signedInEmail == nil ? "giriş yok" : "giriş var")")
        guard signedInEmail != nil else { return }
        await loadProjects()
    }

    func signIn(email: String, password: String) async {
        busy = true
        defer { busy = false }
        do {
            try await client.signIn(email: email, password: password)
            signedInEmail = await client.signedInEmail
            message = "Payda’ya giriş yapıldı."
            await loadProjects()
        } catch { message = error.localizedDescription }
    }

    func signOut() {
        Task { await client.signOut() }
        signedInEmail = nil
        projects = []
        config = nil
        customer = .idle
        customerCache = [:]
        resetProjectData()
        message = "Payda oturumu kapatıldı."
    }

    func loadProjects() async {
        do {
            projects = try await client.projects()
            lastProjectsFetch = Date()
            Self.log("projeler: \(projects.count)")
            if settings.projectID == nil, projects.count == 1 { selectProject(projects[0].id) }
            else if let pid = settings.projectID { await loadConfig(pid) }
        } catch {
            message = error.localizedDescription
            Self.log("projeler okunamadı: \(error.localizedDescription)")
        }
    }

    func selectProject(_ pid: String) {
        settings.projectID = pid
        settings.projectName = projects.first { $0.id == pid }?.name
        customerCache = [:]
        resetProjectData()
        Task { await loadConfig(pid) }
    }

    func loadConfig(_ pid: String) async {
        do {
            let loaded = try await client.project(pid)
            config = loaded.config
            riskThreshold = loaded.riskThreshold
            lastConfigFetch = Date()
            Self.log("proje yüklendi: \(loaded.config.accounts.count) hesap, \(loaded.config.banks.count) banka, \(loaded.config.saleCategories.count) kategori")
            // Sohbet, proje bilgisinden önce tanınmış olabilir: kartı ve müşteri bilgisini şimdi tazele.
            loadCustomer(force: true)
            onChatChanged?()
            syncNow(full: true)
        } catch {
            message = error.localizedDescription
            Self.log("proje yüklenemedi: \(error.localizedDescription)")
        }
    }

    /// Payda'da SONRADAN eklenen hesap/banka/fiyat listesi gibi proje ayarlarını yeniden çeker.
    /// `loadConfig`'in aksine müşteri kartına ve canlı senkrona dokunmaz; eşitleme turunda (20 sn), sayfa
    /// açılınca ve "Yenile" düğmesinde çağrılır. Ne değiştiyse ekranda yazar ("Payda’dan geldi: yeni hesap Shirin").
    func refreshConfig() async {
        guard signedInEmail != nil, let pid = settings.projectID else { return }
        do {
            let revision = projectRevision
            let loaded = try await client.project(pid)
            guard revision == projectRevision else { return }   // beklerken proje değiştirildi
            lastConfigFetch = Date()
            lastConfigError = ""
            // Boş yanıt (belge okunamadı/yok) eldeki çalışan ayarı silmesin.
            if loaded.config.accounts.isEmpty, loaded.config.banks.isEmpty, config?.accounts.isEmpty == false { return }
            if loaded.config != config || loaded.riskThreshold != riskThreshold {
                if let config, let text = PaydaChanges.message(PaydaChanges.describe(config, loaded.config)) { message = text }
                if loaded.riskThreshold != riskThreshold { listEntries = [:] }   // işaretler yeni eşikle yeniden hesaplansın
                config = loaded.config
                riskThreshold = loaded.riskThreshold
                updateSuggestions()
                onChatChanged?()   // açık sohbet yeni eklenen hesapla eşleşebilir
                Self.log("config yenilendi: \(loaded.config.accounts.count) hesap, \(loaded.config.banks.count) banka")
            }
        } catch {
            // Her 20 sn denenir: aynı hata günlüğe bir kez yazılır.
            guard error.localizedDescription != lastConfigError else { return }
            lastConfigError = error.localizedDescription
            Self.log("config yenilenemedi: \(lastConfigError)")
        }
    }

    /// Yeni katılınan / adı değişen projeler (seçili projeye dokunmaz).
    func refreshProjects() async {
        guard signedInEmail != nil, let loaded = try? await client.projects() else { return }
        lastProjectsFetch = Date()
        guard loaded.map(\.id) != projects.map(\.id) || loaded.map(\.name) != projects.map(\.name) else { return }
        projects = loaded
        Self.log("projeler yenilendi: \(loaded.count)")
    }

    /// Payda'ya sık bakmaya değer mi: sohbet uygulaması ya da Gözcü önde.
    var inUse: Bool { frontChatApp != nil || NSApplication.shared.isActive }

    // MARK: - Sohbet izleme

    func start() {
        guard timer == nil else { return }
        activationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.chatRevision += 1
                self.pollChat()
            }
        }
        timer = Timer.scheduledTimer(withTimeInterval: 1.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.pollChat() }
        }
        timer?.tolerance = 0.4
        pollChat()
        startSync()
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        syncTimer?.invalidate()
        syncTimer = nil
        if let activationObserver { NSWorkspace.shared.notificationCenter.removeObserver(activationObserver) }
        activationObserver = nil
        chatRevision += 1
        pendingChatRead = false
    }

    private var frontChatApp: NSRunningApplication? {
        guard let front = NSWorkspace.shared.frontmostApplication, let id = front.bundleIdentifier,
              chatApps[id] != nil || settings.mappings.contains(where: { $0.bundleID == id }) else { return nil }
        return front
    }

    func pollChat() {
        // Sahip: kart, sohbet uygulamasından çıkınca KAYBOLMAZ; son müşteri kartta kalır (yalnız × ile gizlenir).
        // Bu yüzden sohbet okunamayınca (başka uygulama öndeyken, sohbet listesindeyken) eski sohbet silinmez.
        guard AXIsProcessTrusted(), let app = frontChatApp else { return }
        if chatReadInFlight {
            pendingChatRead = true
            return
        }
        chatReadInFlight = true
        let revision = chatRevision
        let pid = app.processIdentifier
        chatReadQueue.async { [weak self] in
            let (result, note) = ChatIdentityReader.readWithNote(app)
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.chatReadInFlight = false
                let pending = self.pendingChatRead
                self.pendingChatRead = false
                guard self.timer != nil else { return }
                if self.chatRevision == revision, self.frontChatApp?.processIdentifier == pid {
                    self.applyChatRead(result, profileNames: note.names)
                    self.reportRead(result, note: note, app: app)
                }
                if pending { self.pollChat() }
            }
        }
    }

    /// Okuma sonucu rapor kara kutusuna; uzun süre okunamazsa raporlayıcı `eksik` gönderir (numara maskeli, ad yalnız var/yok).
    private func reportRead(_ result: ChatIdentity?, note: ChatIdentityReader.ReadNote, app: NSRunningApplication) {
        let event = PaydaOkumaOlayi(uygulama: app.localizedName ?? app.bundleIdentifier ?? "?", hesap: result?.accountKey ?? "",
                                    numaraMaskeli: result?.phone.map { Self.mask($0) }, adVar: result?.chatName != nil,
                                    sohbetAcik: note.chatOpen, belirsiz: note.ambiguous, ms: note.milliseconds)
        Raporlayici.shared.paydaOkuma(event, iz: note.trace)
    }

    func applyChatRead(_ result: ChatIdentity?, profileNames: Set<String> = []) {
        var identity = result
        if let read = identity {
            if let username = read.phone, PaydaPhone.isUsername(username) {
                // Profil açıkken okunan kullanıcı adı kişiye bağlanır: profil kapalıyken de bilinir.
                if let key = read.nameKey {
                    learn(key, phone: username, unique: read.peerID != nil, typed: false)
                } else if let previous = currentChat, previous.isTelegram, previous.peerID == nil, previous.bundleID == read.bundleID,
                          let name = previous.chatName, profileNames.contains(name) {
                    // Profil sohbetin yerine açıldıysa başlık görünmez; az önceki sohbetin adı profilde yazıyorsa aynı kişidir.
                    identity = ChatIdentity(bundleID: read.bundleID, appName: read.appName, windowTitle: read.windowTitle,
                                            phone: username, chatName: name, isTelegram: true)
                    if let key = identity?.nameKey { learn(key, phone: username, unique: false, typed: false) }
                }
            }
            if let current = identity {
                let found = ChatMemory.resolve(known: current.nameKey.flatMap { settings.knownNumbers[$0] }, read: current.phone)
                if let value = found.value, found.fromMemory { identity = current.with(phone: value, fromMemory: true) }
            }
        }
        guard let identity, identity != currentChat else { return }
        currentChat = identity
        Self.log("sohbet: \(identity.appName) numara \(Self.mask(identity.phone)) ad \(identity.chatName == nil ? "yok" : "var") hesap \(account(for: identity) == nil ? "eşlenmedi" : "var")")
        loadCustomer()
        updateSuggestions()
        onChatChanged?()
    }

    /// Görüşülen hesap: elle eşleme > (test eşlemesi) > Ferdium'da açık servis adının Payda hesabıyla eşleşmesi.
    func account(for chat: ChatIdentity?) -> String? {
        guard let chat else { return nil }
        if let demo = demoMapping, demo.matches(chat) { return demo.account }
        if let mapped = settings.account(for: chat) { return mapped }
        return config.flatMap { PaydaAccountMatch.match(chat.accountKey, accounts: $0.accounts) }
    }

    /// Hesabın nereden geldiği (formda gösterilir).
    func accountSource(for chat: ChatIdentity?) -> String? {
        guard let chat, let account = account(for: chat) else { return nil }
        if settings.account(for: chat) != nil { return "\(chat.appName)\(chat.accountKey.isEmpty ? "" : " · \(chat.accountKey)") eşlemesi" }
        return "\(chat.appName)’da açık hesap: \(chat.accountKey.isEmpty ? account : chat.accountKey)"
    }

    func loadCustomer(force: Bool = false) {
        customerTask?.cancel()
        guard let phone = currentChat?.phone, let pid = settings.projectID, signedInEmail != nil else {
            customer = .idle
            return
        }
        if !force, let cached = customerCache[phone], Date().timeIntervalSince(cached.at) < 60 {
            customer = cached.state
            return
        }
        customer = .loading
        let revision = projectRevision
        customerTask = Task { [weak self, client] in
            let state: CustomerState
            do {
                if let card = try await client.customer(pid, phone: phone) { state = .found(card) } else { state = .notFound }
            } catch { state = .failed(error.localizedDescription) }
            guard !Task.isCancelled, let self, self.currentChat?.phone == phone, self.projectRevision == revision else { return }
            self.customer = state
            self.customerCache[phone] = (state, Date())
            if self.customerCache.count > 512 {
                for key in self.customerCache.sorted(by: { $0.value.at < $1.value.at }).prefix(64).map(\.key) {
                    self.customerCache.removeValue(forKey: key)
                }
            }
        }
    }

    // MARK: - Liste işaretleri

    /// Görünen satırların numaraları için eksik/eskimiş durumları arka planda getirir (en çok 4 aynı anda).
    func requestListStatuses(_ phones: [String]) {
        guard isReady, let pid = settings.projectID else { return }
        let revision = projectRevision
        let stale = phones.map(PaydaPhone.canonical).filter { key in
            guard !key.isEmpty, !listInFlight.contains(key) else { return false }
            guard let entry = listEntries[key] else { return true }
            return Date().timeIntervalSince(entry.fetchedAt) > 120
        }
        for key in Set(stale).prefix(max(0, 4 - listInFlight.count)) {
            listInFlight.insert(key)
            let threshold = riskThreshold
            Task { [weak self, client] in
                let card: PaydaCustomer?
                do { card = try await client.customer(pid, phone: key) }
                catch {
                    if let self, self.projectRevision == revision { self.listInFlight.remove(key) }
                    return
                }
                guard let self, self.projectRevision == revision else { return }
                self.listInFlight.remove(key)
                let status = PaydaListStatus.classify(exists: card != nil, count: card?.count ?? 0,
                                                      purchaseCount: card?.purchases.count ?? 0, touches: card?.touches ?? [],
                                                      blocked: card?.blocked ?? false, fraud: card?.fraud ?? false,
                                                      threshold: threshold)
                let last = ((card?.purchases.map(\.atMs) ?? []) + (card?.touches.map(\.atMs) ?? [])).max()
                self.listEntries[key] = ListEntry(status: status, lastRecordMs: last, fetchedAt: Date())
                if self.listEntries.count > 512 {
                    for key in self.listEntries.sorted(by: { $0.value.fetchedAt < $1.value.fetchedAt }).prefix(64).map(\.key) {
                        self.listEntries.removeValue(forKey: key)
                    }
                }
            }
        }
    }

    /// Listedeki satır Payda'da kim? Telegram satırında numara yazmaz: kullanıcı adı ya da daha önce kaydedilen anahtar kullanılır.
    func listPerson(_ row: ChatListRow) -> ChatListPerson {
        .resolve(read: row.phone, known: row.nameKey.flatMap { settings.knownNumbers[$0] }, checked: row.checked)
    }

    func resetCustomerReads() {
        projectRevision &+= 1
        customerTask?.cancel()
        listInFlight.removeAll()
        listEntries.removeAll()
        customer = .idle
    }

    func listEntry(for phone: String) -> ListEntry? { listEntries[PaydaPhone.canonical(phone)] }

    func invalidateList(_ phone: String) { listEntries[PaydaPhone.canonical(phone)] = nil }

    // MARK: - İpuçları (yalnız kullanıcının kendi yazdıkları)

    /// Ortak olay musluğundan gelen (Gözcü'nün üretmediği) tuş olayı.
    func observe(_ type: CGEventType, event: CGEvent) {
        guard type == .keyDown, settings.collectHints, let chat = currentChat, frontChatApp != nil else { return }
        let flags = event.flags
        if flags.contains(.maskCommand) || flags.contains(.maskControl) { return }
        let key = Int(event.getIntegerValueField(.keyboardEventKeycode))
        if let phone = chat.phone { noteActivity(phone: phone) }
        if key == kVK_Delete { tracker.record(typed: "\u{8}", conversation: chat.conversationKey); return }
        if key == kVK_Return || key == kVK_ANSI_KeypadEnter { tracker.record(typed: "\n", conversation: chat.conversationKey); return }
        guard let text = NSEvent(cgEvent: event)?.characters, !text.isEmpty,
              !text.unicodeScalars.contains(where: { $0.properties.generalCategory == .control }) else { return }
        tracker.record(typed: text, conversation: chat.conversationKey)
        scheduleSuggestionUpdate()
    }

    /// Hazır Yanıtlar bir yanıtı genişlettiğinde: yanıt başlığı ve metni sohbet ipucu olur.
    func recordReply(title: String, content: String) {
        guard settings.collectHints, let chat = currentChat, frontChatApp != nil else { return }
        tracker.record(reply: title, content: content, conversation: chat.conversationKey)
        if let phone = chat.phone { noteActivity(phone: phone) }
        scheduleSuggestionUpdate()
    }

    /// Bu sohbette kullanıcının yazdıkları (öneriler için; kişisel veri dışarı çıkmaz).
    func typedContext(for chat: ChatIdentity?) -> String {
        guard let chat, let context = tracker.context(for: chat.conversationKey) else { return "" }
        return context.typedTail
    }

    /// Yalnız önizleme: örnek müşteri kartı (3 alım).
    /// Yalnız `--kart-yeri-sinama`: ağsız, oturum açılmış gibi (kart gösterilebilsin).
    func markPreviewSignedIn() { signedInEmail = "onizleme@ornek.test" }

    func customerPreview(fraud: Bool = false) {
        let day = 86_400_000.0, now = Date().timeIntervalSince1970 * 1000
        let rows: [[String: Any]] = [
            ["atMs": now - 2 * day, "cat": "Video", "acc": "Mia", "bank": "Akbank", "amount": 70.0, "cur": "CHF", "amountTry": 4242.0],
            ["atMs": now - 9 * day, "cat": "Sexchat", "acc": "Lara", "bank": "Ziraat", "amount": 55.0, "cur": "CHF", "amountTry": 3300.0],
            ["atMs": now - 20 * day, "cat": "Fotoğraf", "acc": "Mia", "bank": "Akbank", "amount": 25.0, "cur": "CHF", "amountTry": 1500.0]]
        let touches: [[String: Any]] = [
            ["atMs": now - 1 * day, "acc": "Lara", "want": "Cam istiyor", "outcome": "refused", "bankSeen": true, "bank": "Ziraat"],
            ["atMs": now - 5 * day, "acc": "Mia", "want": "Belirtmedi", "outcome": "nofollow", "bankSeen": false, "bank": ""]]
        var fields: [String: Any] = ["count": Int64(3), "totalTry": 9042.0, "purchases": rows, "touches": touches]
        // Eski Payda biçimi (yalnız engel + işaretli not): kart yine DOLANDIRICI göstermeli.
        if fraud { fields.merge(["blocked": true, "blockNote": "DOLANDIRICI · Sahte dekont gönderdi", "blockedByName": "Ece"]) { $1 } }
        customer = .found(PaydaCustomer(phone: "41791234567", fields: fields))
    }

    /// Yalnız `--payda-form-onizleme`: ağsız, test verisiyle form çizimi için durumu doldurur.
    func loadPreview(config: PaydaProjectConfig, chat: ChatIdentity, typed: String, reply: (String, String)) {
        self.config = config
        currentChat = chat
        tracker.record(reply: reply.0, content: reply.1, conversation: chat.conversationKey)
        tracker.record(typed: typed, conversation: chat.conversationKey)
        rates = PaydaRates.Snapshot(rates: ["CHF": 60.61, "EUR": 55.56, "USD": 50.76], source: "önizleme", fetchedAt: Date())
    }

    // MARK: - Form

    /// Aldı (satış) formundaki türler — Payda'nın kendi listesi (Gözcü ayrı liste tutmaz; sahip 2026-12-07).
    var saleOptions: [String] { PaydaCategories.saleOptions(paydaCategories: config?.saleCategories ?? []) }

    /// Almadı (görüşme) "Ne istedi?" seçenekleri — yine Payda'nın listesi; önce cam/buluşma talepleri.
    var touchOptions: [PaydaCategories.TouchOption] {
        PaydaCategories.touchOptions(paydaCategories: config?.saleCategories ?? [])
    }

    func makeDraft() -> SaleDraft? {
        guard let config else { return nil }
        let chat = currentChat
        let account = self.account(for: chat)
        return SaleDraftBuilder.build(phone: chat?.phone, context: chat.flatMap { tracker.context(for: $0.conversationKey) },
                                      project: config, mappedAccount: account,
                                      lastTone: account.flatMap { settings.lastTone[$0] })
    }

    /// Öndeki sohbet penceresini (Ferdium'da açık servisi) bir Payda hesabına eşler.
    func mapCurrentChat(to account: String) {
        guard let chat = currentChat else { return }
        settings.mappings.removeAll { $0.bundleID == chat.bundleID && $0.titleContains == chat.accountKey }
        settings.mappings.append(PaydaAccountMapping(bundleID: chat.bundleID, appName: chat.appName,
                                                     titleContains: chat.accountKey, account: account))
        message = "\(chat.appName)\(chat.accountKey.isEmpty ? "" : " · \(chat.accountKey)") → \(account) eşlendi."
        onChatChanged?()
    }

    /// Kayıtlı kişide numara formda yazıldıysa ada bağla; bir dahaki sefere kart kendiliğinden açılır.
    private func remember(phone: String) {
        guard let chat = currentChat, chat.phone == nil || chat.fromMemory || TelegramID.peer(of: chat.phone) != nil, let key = chat.nameKey,
              !PaydaPhone.canonical(phone).isEmpty, PaydaPhone.canonical(phone) != PaydaPhone.canonical(chat.phone ?? "") else { return }
        learn(key, phone: phone, unique: !chat.isTelegram || chat.peerID != nil, typed: true)
        currentChat = chat.with(phone: phone, fromMemory: settings.knownNumbers[key]?.isEmpty == false)
        onChatChanged?()
    }

    private func learn(_ key: String, phone: String, unique: Bool, typed: Bool) {
        let next = ChatMemory.learn(known: settings.knownNumbers[key], value: phone, unique: unique, typed: typed)
        if settings.knownNumbers[key] != next { settings.knownNumbers[key] = next }
    }

    /// Kuru tazeler (30 dakikadan eskiyse). Payda web istemcisiyle aynı kaynaklar.
    func refreshRates(force: Bool = false) async {
        if !force, let rates, Date().timeIntervalSince(rates.fetchedAt) < 1_800 { return }
        if let snapshot = await PaydaRates.fetch() { rates = snapshot }
    }

    /// Satış kaydı (Payda `addTxn`; gövde Payda web istemcisinin gönderdiğiyle aynı biçimde).
    /// Başarılıysa sohbet ipuçları temizlenir ve kart tazelenir.
    func submitSale(clientTxnID: String, phone: String, account: String, bank: String, amount: Double, currency: String,
                    category: String, tone: String, priceList: String, note: String) async -> Bool {
        guard let pid = settings.projectID else { message = "Önce Payda projesini seç."; return false }
        guard amount > 0 else { message = "Tutar sıfırdan büyük olmalı."; return false }
        busy = true
        defer { busy = false }
        var sale: [String: Any] = ["acc": account, "amount": amount, "cur": currency,
                                   "name": "\(category.isEmpty ? "Satış" : category) · \(account)",
                                   "platform": bank, "customerPhone": phone, "cat": category, "tone": tone,
                                   "note": note.trimmingCharacters(in: .whitespacesAndNewlines), "fiyatListesi": priceList]
        if currency != "TL" {
            await refreshRates()
            guard let rates, let rate = rates.rates[currency], let chf = rates.rates["CHF"] else {
                message = "Canlı kur alınamadı; döviz satışı gönderilmedi (Payda eksik kuru 1 TL sayardı). İnternet bağlantısını kontrol edip tekrar dene."
                return false
            }
            sale["rateTry"] = rate
            sale["chfTry"] = chf
        } else if let chf = rates?.rates["CHF"] {
            sale["chfTry"] = chf
        }
        do {
            // clientTxnId: aynı form iki kez gönderilse de Payda tek satır yazar (duplicate:true).
            _ = try await client.call("addTxn", data: ["pid": pid, "type": "sale", "clientTxnId": clientTxnID, "data": sale])
            settings.lastTone[account] = tone
            remember(phone: phone)
            invalidateList(phone)
            if let key = currentChat?.conversationKey { tracker.clear(key) }
            message = "Satış Payda’ya kaydedildi: \(SaleDraftBuilderFormat.amount(amount)) \(currency), \(account)."
            loadCustomer(force: true)
            return true
        } catch {
            message = error.localizedDescription
            return false
        }
    }

    /// Satın almayan görüşme kaydı (Payda `logTouch`; alanlar Payda web istemcisiyle aynı).
    /// - outcome: refused (almadı) · negative (olumsuz) · nofollow (dönmedi) · bought (aldı)
    /// - bank: gösterilen banka; "yok" = görmedi (Payda web formuyla aynı).
    func submitTouch(phone: String, account: String, wantCode: String, want: String, outcome: String, bank: String,
                     priceList: String) async -> Bool {
        guard let pid = settings.projectID else { message = "Önce Payda projesini seç."; return false }
        busy = true
        defer { busy = false }
        let bankSeen = !bank.isEmpty && bank != "yok"
        let data: [String: Any] = ["pid": pid, "phone": phone, "acc": account, "wantKod": wantCode, "want": want, "outcome": outcome,
                                   "bankSeen": bankSeen, "bank": bankSeen ? bank : "", "fiyatListesi": priceList]
        do {
            _ = try await client.call("logTouch", data: data)
            remember(phone: phone)
            invalidateList(phone)
            if let key = currentChat?.conversationKey { tracker.clear(key) }
            message = "Görüşme Payda’ya kaydedildi (\(account))."
            loadCustomer(force: true)
            return true
        } catch {
            message = error.localizedDescription
            return false
        }
    }

    /// Kartta tek dokunuş "Cam istiyor" (Payda'daki düğmenin karşılığı): hiçbir şey gösterilmedi —
    /// banka Görmedi, fiyat listesi Göstermedim, sonuç Almadı. Hesap eşlenmemişse kaydetmez (form açılır).
    func quickCam() async -> Bool { await quickTouch(code: "goruntulu", fallback: "Cam istiyor") }

    /// Kartta tek dokunuş "Buluşma istiyor" (sahip: iç ayarları Cam istiyor ile aynı).
    func quickMeet() async -> Bool { await quickTouch(code: "bulusma", fallback: "Buluşma istiyor") }

    /// Payda web'deki aynı düğmelerle aynı kayıt: talep kodu, "ne istiyor" metni, banka Görmedi, liste Göstermedim, Almadı.
    private func quickTouch(code: String, fallback: String) async -> Bool {
        guard let phone = currentChat?.phone else { message = "Bu sohbette numara ya da kullanıcı adı okunamadı."; return false }
        guard let account = account(for: currentChat) else { message = "Hesap eşlenmedi — formdan hesabı seç."; return false }
        let ok = await submitTouch(phone: PaydaPhone.normalize(phone), account: account, wantCode: code,
                                   want: PaydaCategories.quickWant(code: code), outcome: "refused", bank: "yok",
                                   priceList: PaydaProjectConfig.notShown)
        if ok { message = "\(fallback) kaydedildi (\(account)) · hiçbir şey gösterilmedi · Almadı." }
        return ok
    }

    /// Payda `blockCustomer`: numara TÜM hesaplarda engellenir; `fraud` ise "Dolandırıcı" olarak işaretlenir.
    /// Kaldırmayı (unblock) Payda yalnız yönetici/ortağa izin verir.
    func setBlock(phone: String, block: Bool, fraud: Bool, note: String) async -> Bool {
        guard let pid = settings.projectID else { message = "Önce Payda projesini seç."; return false }
        busy = true
        defer { busy = false }
        var data: [String: Any] = ["pid": pid, "phone": phone, "op": block ? "block" : "unblock"]
        if block {
            data["fraud"] = fraud
            // Not "DOLANDIRICI · …" diye başlar: eski Payda `fraud` alanını bilmese de işaret notla taşınır.
            data["note"] = fraud ? PaydaFraud.note(note) : note.trimmingCharacters(in: .whitespacesAndNewlines)
        }
        do {
            _ = try await client.call("blockCustomer", data: data)
            invalidateList(phone)
            message = block ? (fraud ? "Dolandırıcı olarak işaretlendi — tüm hesaplarda geçerli." : "Engellendi — tüm hesaplarda geçerli.")
                : "Engel kaldırıldı."
            // Eski Payda sürümü `fraud` alanını tanımaz, yalnız engeller: bunu sessiz geçme.
            if block, fraud, let card = try? await client.customer(pid, phone: phone), !card.fraud {
                message = "Bu müşteri zaten engelliydi; Payda’nın şu anki sürümü engelin üstüne “Dolandırıcı” yazamıyor. Yönetici engeli kaldırıp yeniden işaretlesin ya da Payda güncellensin."
                loadCustomer(force: true)
                return false
            }
            loadCustomer(force: true)
            return true
        } catch {
            message = error.localizedDescription
            return false
        }
    }
}

enum SaleDraftBuilderFormat {
    static func amount(_ value: Double) -> String {
        value.rounded() == value ? String(Int(value)) : String(format: "%.2f", value)
    }
}
