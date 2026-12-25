import AppKit
import GozcuCore

/// Payda ile arka plan eşitleme: ekip kayıtlarında canlı yenileme, kendi hatırlatmaların, ortak hazır metinler,
/// "bugün doldurulmadı" sayacı ve seslendirme. Hiçbiri kendiliğinden Payda'ya YAZMAZ; yazmalar düğmeyle olur.
extension PaydaBridge {
    static let syncInterval: TimeInterval = 20

    func startSync() {
        notifier.onReminderDone = { [weak self] id in
            Task { await self?.completeReminder(id) }
        }
        syncTimer = Timer.scheduledTimer(withTimeInterval: Self.syncInterval, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.syncNow() }
        }
        syncTimer?.tolerance = 3
    }

    func resetProjectData() {
        snippets = []
        snippetSuggestions = []
        reminders = []
        customerCursor = nil
        lastReminderFetch = .distantPast
        lastSnippetFetch = .distantPast
        lastConfigFetch = .distantPast
        voiceAliases = nil
        voiceStatus = ""
        resetCustomerReads()
    }

    /// Tek eşitleme turu. `full`: proje yeni yüklendi; metin ve hatırlatmaları beklemeden çek.
    func syncNow(full: Bool = false) {
        guard isReady, let pid = settings.projectID else { return }
        // Süren tur varken gelen istek kaybolmaz: tur bitince bir kez daha döner.
        if syncing { syncAgain = true; syncAgainFull = syncAgainFull || full; return }
        syncing = true
        Task {
            defer {
                syncing = false
                if syncAgain {
                    let again = syncAgainFull
                    syncAgain = false
                    syncAgainFull = false
                    syncNow(full: again)
                }
            }
            // Payda'daki yenilik (hesap, banka, tür, hazır not) düğmeye basmadan gelsin.
            let active = inUse
            if PaydaChanges.isDue(last: lastConfigFetch, now: Date(), inUse: active) { await refreshConfig() }
            if full || PaydaChanges.isDue(last: lastSnippetFetch, now: Date(), inUse: active) { await refreshSnippets(pid) }
            if PaydaChanges.isDue(last: lastProjectsFetch, now: Date(), inUse: false) { await refreshProjects() }
            if full || Date().timeIntervalSince(lastReminderFetch) > 60 { await refreshReminders(pid) }
            // Canlı yenileme yalnız sohbet uygulaması öndeyken (kart/liste görünürken); imleç kaldığı yerden devam eder.
            if settings.liveRefreshOn, currentChat != nil || customerCursor == nil { await refreshChangedCustomers(pid) }
            notifyDueReminders()
            updateUnfilled()
        }
    }

    /// Kullanıcı formu ya da metin aktarmayı açtı: bekleme süresi dolmasa da Payda'ya hemen sorulur (en çok 5 sn'de bir).
    func refreshFromPayda() {
        guard isReady, persists, Date().timeIntervalSince(lastOnDemand) > 5 else { return }
        lastOnDemand = Date()
        let due = Date().addingTimeInterval(-600)
        lastConfigFetch = due
        lastSnippetFetch = due
        syncNow()
    }

    // MARK: - Canlı yenileme (7)

    func refreshChangedCustomers(_ pid: String) async {
        do {
            let result = try await client.changedCustomers(pid, after: customerCursor)
            let first = customerCursor == nil
            customerCursor = result.cursor
            guard !first, !result.ids.isEmpty else { return }
            let changed = Set(result.ids.map(PaydaPhone.canonical))
            for key in changed { listEntries[key] = nil }
            customerCache = customerCache.filter { !changed.contains(PaydaPhone.canonical($0.key)) }
            lastLiveRefresh = Date()
            if let phone = currentChat?.phone, changed.contains(PaydaPhone.canonical(phone)) {
                loadCustomer(force: true)
                Self.log("canlı: açık müşterinin kartı tazelendi (\(Self.mask(phone)))")
            }
            Self.log("canlı: \(changed.count) müşteri kartı değişti, işaretler tazelenecek")
        } catch {
            Self.log("canlı yenileme okunamadı: \(error.localizedDescription)")
        }
    }

    // MARK: - Hazır metinler (1)

    func refreshSnippets(_ pid: String) async {
        do {
            let loaded = try await client.snippets(pid)
            guard settings.projectID == pid else { return }   // beklerken proje değiştirildi
            let first = lastSnippetFetch == .distantPast
            lastSnippetFetch = Date()
            let next = loaded ?? []
            if snippetsAllowed != (loaded != nil) { snippetsAllowed = loaded != nil }
            guard first || next != snippets else { return }
            if !first, let text = PaydaChanges.message(PaydaChanges.describe(snippets, next)) {
                message = text
                Self.log("hazır notlar yenilendi: \(next.count)")
            }
            snippets = next
            updateSuggestions()
            onSnippetsChanged?(snippets)
        } catch {
            Self.log("hazır metinler okunamadı: \(error.localizedDescription)")
        }
    }

    /// Kullanıcı yazarken öneriyi hemen değil, yazmaya ara verince hesaplar (tuş olayı bekletilmez).
    func scheduleSuggestionUpdate() {
        guard !snippets.isEmpty else { return }
        suggestionWork?.cancel()
        let work = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.updateSuggestions() } }
        suggestionWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4, execute: work)
    }

    func updateSuggestions() {
        let next = PaydaSnippetMatcher.suggestions(snippets, typed: typedContext(for: currentChat), banks: config?.banks ?? [])
        if next != snippetSuggestions { snippetSuggestions = next }
    }

    func copy(_ snippet: PaydaSnippet) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(snippet.body, forType: .string)
        message = "“\(snippet.displayTitle)” panoya kopyalandı — sohbette ⌘V."
    }

    // MARK: - Hatırlatmalar (4) — bildirim yalnız ekleyene (sorgu `byUid == kendi uid`)

    func refreshReminders(_ pid: String) async {
        do {
            reminders = try await client.myReminders(pid)
            lastReminderFetch = Date()
            let open = Set(reminders.map(\.id))
            let pruned = notifiedReminders.intersection(open)
            if pruned != notifiedReminders {
                notifiedReminders = pruned
                if persists { UserDefaults.standard.set(Array(pruned), forKey: "paydaBildirilenHatirlatmalar") }
            }
        } catch {
            Self.log("hatırlatmalar okunamadı: \(error.localizedDescription)")
        }
    }

    func notifyDueReminders() {
        let due = ReminderSchedule.due(reminders, now: Date(), notified: notifiedReminders)
        guard !due.isEmpty else { return }
        for reminder in due {
            let detail = [reminder.account.isEmpty ? nil : reminder.account,
                          reminder.phone.isEmpty ? nil : PaydaPhone.mask(reminder.phone)].compactMap { $0 }.joined(separator: " · ")
            notifier.post(id: "payda-hatirlatma-\(reminder.id)", title: "Payda hatırlatması",
                          body: reminder.note + (detail.isEmpty ? "" : "\n\(detail)"), reminderID: reminder.id)
            notifiedReminders.insert(reminder.id)
        }
        if persists { UserDefaults.standard.set(Array(notifiedReminders), forKey: "paydaBildirilenHatirlatmalar") }
        Self.log("hatırlatma bildirimi: \(due.count)")
    }

    /// Açık sohbetin müşterisine bağlı açık hatırlatmalar.
    var currentReminders: [PaydaReminder] {
        guard let phone = currentChat?.phone else { return [] }
        return reminders.filter { $0.belongs(to: phone) }
    }

    func addReminder(due: Date, note: String) async -> Bool {
        guard let pid = settings.projectID else { message = "Önce Payda projesini seç."; return false }
        let text = note.trimmingCharacters(in: .whitespacesAndNewlines)
        let chat = currentChat
        var data: [String: Any] = ["pid": pid, "op": "add", "note": text.isEmpty ? "Tekrar yaz" : String(text.prefix(200)),
                                   "dueAtMs": Int(due.timeIntervalSince1970 * 1000)]
        if let account = account(for: chat) { data["acc"] = account }
        if let phone = chat?.phone { data["phone"] = phone }
        do {
            _ = try await client.call("setReminder", data: data)
            message = "Hatırlatma eklendi: \(due.formatted(date: .abbreviated, time: .shortened)). Bildirim yalnız sana gelir."
            Self.log("hatırlatma eklendi (\(Self.mask(chat?.phone)))")
            await refreshReminders(pid)
            return true
        } catch {
            message = error.localizedDescription
            return false
        }
    }

    func completeReminder(_ id: String) async {
        guard let pid = settings.projectID else { return }
        do {
            _ = try await client.call("setReminder", data: ["pid": pid, "op": "done", "id": id])
            reminders.removeAll { $0.id == id }
            Self.log("hatırlatma kapatıldı")
        } catch {
            message = error.localizedDescription
        }
    }

    // MARK: - Doldurulmadı sayacı + gün sonu bildirimi (2)

    func noteActivity(phone: String) {
        if unfilled.record(phone: phone, at: Date()), persists { unfilled.save() }
    }

    func updateUnfilled() {
        let now = Date()
        if unfilled.roll(to: now), persists { unfilled.save() }
        requestListStatuses(Array(unfilled.typed.keys))
        let open = unfilled.unfilled(now: now) { key in
            guard let entry = listEntries[key] else { return .unknown }
            return entry.lastRecordMs.map { .at($0) } ?? .none
        }
        if open != unfilledPhones { unfilledPhones = open }
        let time = settings.endOfDayTime
        guard settings.endOfDayOn, unfilled.shouldNotify(now: now, hour: time.hour, minute: time.minute) else { return }
        unfilled.notifiedDay = UnfilledChats.dayKey(now)
        if persists { unfilled.save() }
        Self.log("gün sonu: \(open.count) sohbet doldurulmadı")
        guard !open.isEmpty else { return }
        notifier.post(id: "payda-gun-sonu-\(unfilled.day)",
                      title: "Bugün \(open.count) sohbet Payda’ya girilmedi",
                      body: open.map { PaydaPhone.mask($0) }.joined(separator: ", "))
    }

    // MARK: - Seslendirme (8) — Payda `sesDurum` / `sesUret` (ElevenLabs; anahtar Payda sunucusunda)

    func loadVoices() async {
        guard let pid = settings.projectID else { return }
        do {
            let result = try await client.call("sesDurum", data: ["pid": pid]) as? [String: Any] ?? [:]
            let open = result["acik"] as? Bool ?? false
            let aliases = (result["takmaAdlar"] as? [Any] ?? []).compactMap { $0 as? String }
            voiceAliases = open ? aliases : []
            voiceStatus = !open ? "Payda’da ses anahtarı girilmemiş (Payda → Ayarlar → Ses)."
                : aliases.isEmpty ? "Payda’da henüz ses tanımlı değil (Payda → Ayarlar → Ses)." : ""
        } catch {
            voiceAliases = []
            voiceStatus = error.localizedDescription
        }
    }

    func voiceAlias(for account: String?) -> String? {
        VoiceAliasPicker.pick(account: account, aliases: voiceAliases ?? [],
                              override: account.flatMap { settings.voiceOverrides?[$0] })
    }

    /// Sınama geçici klasör verir; kullanıcının Müzik klasörüne yazılmaz.
    nonisolated(unsafe) static var voiceFolderOverride: URL?
    static var voiceFolder: URL {
        voiceFolderOverride ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Music/Gözcü Ses", isDirectory: true)
    }

    /// Metni seçilen sesle seslendirir; dosyayı `~/Music/Gözcü Ses` içine yazar. Metin günlüğe yazılmaz.
    func generateVoice(text: String, alias: String, account: String?) async -> URL? {
        guard let pid = settings.projectID else { voiceStatus = "Önce Payda projesini seç."; return nil }
        busy = true
        defer { busy = false }
        do {
            // Duygu etiketleri Türkçe yazılır, Payda'ya İngilizcesi gider (Payda'nın kendi ekranıyla aynı).
            let result = try await client.call("sesUret", data: ["pid": pid, "takmaAd": alias, "metin": PaydaVoiceTags.translate(text)], slow: true)
                as? [String: Any] ?? [:]
            guard let base64 = result["ses"] as? String, let audio = Data(base64Encoded: base64), !audio.isEmpty else {
                voiceStatus = "Payda ses dosyası döndürmedi."
                return nil
            }
            let ext = (result["mime"] as? String ?? "").contains("wav") ? "wav" : "mp3"
            let formatter = DateFormatter()
            formatter.locale = Locale(identifier: "en_US_POSIX")
            formatter.dateFormat = "yyyy-MM-dd HH.mm.ss"
            let stamp = formatter.string(from: Date())
            let name = "\(account ?? alias) \(stamp).\(ext)".replacingOccurrences(of: "/", with: "-")
            try FileManager.default.createDirectory(at: Self.voiceFolder, withIntermediateDirectories: true)
            let url = Self.voiceFolder.appendingPathComponent(name)
            try audio.write(to: url, options: .atomic)
            voiceStatus = ""
            Self.log("ses üretildi: \(result["karakter"] ?? text.count) karakter, \(audio.count / 1024) KB")
            return url
        } catch {
            voiceStatus = error.localizedDescription
            Self.log("ses üretilemedi: \(error.localizedDescription)")
            return nil
        }
    }
}

extension PaydaBridge {
    /// Yalnız önizleme: ağsız örnek veri.
    func loadPreviewExtras() {
        snippets = [PaydaSnippet(category: "Bankalar", title: "Ziraat IBAN", body: "Ziraat Bankası · TR00 0000 0000 0000 0000 0000 00"),
                    PaydaSnippet(category: "Bankalar", title: "Akbank IBAN", body: "Akbank · TR11 1111 1111 1111 1111 1111 11"),
                    PaydaSnippet(category: "Fiyatlar", title: "Fiyat listesi 2026", body: "6 videos und 10 bilder 50.-\n12 videos 70.-")]
        updateSuggestions()
        reminders = [PaydaReminder(id: "r1", note: "Tekrar yaz", dueAtMs: (Date().timeIntervalSince1970 + 2 * 86_400) * 1000,
                                   phone: currentChat?.phone ?? "", account: "Mia", done: false)]
        unfilledPhones = ["41760000001", "41760000002", "41760000003"]
        voiceAliases = ["Sarah"]
        customerPreview()
    }
}

extension UnfilledChats {
    private static let key = "paydaDoldurulmadi"

    static func load() -> UnfilledChats {
        guard let data = UserDefaults.standard.data(forKey: key),
              let value = try? JSONDecoder().decode(UnfilledChats.self, from: data) else { return UnfilledChats() }
        return value
    }

    func save() {
        if let data = try? JSONEncoder().encode(self) { UserDefaults.standard.set(data, forKey: Self.key) }
    }
}
