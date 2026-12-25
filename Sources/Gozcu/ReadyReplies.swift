import AppKit
import Carbon.HIToolbox
import Combine
import GozcuCore

/// Gözcü'nün kendi Hazır Yanıtlar motoru: kitaplık, kalıcılık ve yazarken genişletme.
///
/// Tuşlar Gözcü'nün ortak olay musluğundan (`ToolInputMonitor`) gelir. Karakterler klavye düzeninin
/// ürettiği gerçek metinden okunur; kısayolun son tuşu yutulur, önceki karakterler silinir ve yanıt
/// yapıştırılır, kullanıcının panosu hemen geri konur. (Tuş tuş yazmak, uygulamanın otomatik
/// düzeltmesine takılıyordu: TextEdit "üzerinden" kelimesini "überwinden" yaptı.)
@MainActor
final class ReadyReplies: ObservableObject {
    @Published private(set) var library: ReadyReplyLibrary
    @Published private(set) var loadError: String?
    @Published private(set) var lastExpansion: (title: String, app: String, date: Date)?
    /// Bir yanıt genişletildiğinde (başlık, metin) — Payda sohbet ipuçları için.
    var onExpanded: ((String, String) -> Void)?

    private let url: URL
    private var snippets: [PaydaSnippet] = []
    private var matcher = ReplyMatcher()
    private var saveWork: DispatchWorkItem?
    /// Genişletme sürerken kullanıcının yeni tuşları bekletilir ve sonra sırayla geri gönderilir;
    /// böylece silme/yapıştırma ile kullanıcının yazdığı karışmaz.
    private var expanding = false
    private var expansionStarted = Date.distantPast
    private var heldEvents: [CGEvent] = []
    private var activationObserver: NSObjectProtocol?
    private let ownBundleID = Bundle.main.bundleIdentifier ?? "com.sami.gozcu"
    private static let logURL = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Logs/Gozcu-yanitlar.log")

    init(url: URL = ReadyReplyLibrary.defaultURL, legacyURL: URL = ReadyReplyLibrary.legacyURL) {
        self.url = url
        var loaded: ReadyReplyLibrary
        var problem: String?
        do { loaded = try ReadyReplyLibrary.load(from: url) } catch {
            // Bozuk dosyanın üzerine yazmamak için kenara al, boş başla.
            let backup = url.deletingPathExtension().appendingPathExtension("bozuk-\(Int(Date().timeIntervalSince1970)).json")
            try? FileManager.default.moveItem(at: url, to: backup)
            loaded = ReadyReplyLibrary()
            problem = "Yanıt dosyası okunamadı; \(backup.lastPathComponent) olarak saklandı."
        }
        if !loaded.importedLegacy, let data = try? Data(contentsOf: legacyURL) {
            let added = loaded.merge(legacy: ReadyReplyLibrary.importLegacy(data: data))
            try? loaded.save(to: url)
            Self.log("eski Hazır Yanıtlar kitaplığından \(added) yanıt aktarıldı")
        }
        library = loaded
        loadError = problem
        matcher.update(replies: loaded.activeReplies)
        activationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification, object: nil, queue: .main
        ) { [weak self] _ in MainActor.assumeIsolated { self?.matcher.reset() } }
    }

    deinit {
        if let activationObserver { NSWorkspace.shared.notificationCenter.removeObserver(activationObserver) }
    }

    // MARK: - Kitaplık

    var replies: [ReadyReply] { library.replies }

    func reply(_ id: ReadyReply.ID?) -> ReadyReply? {
        guard let id else { return nil }
        return library.replies.first { $0.id == id }
    }

    func issue(for reply: ReadyReply) -> ReadyReplyIssue? { library.issue(for: reply) }

    @discardableResult
    func add() -> ReadyReply.ID {
        var index = library.replies.count + 1
        while library.replies.contains(where: { $0.abbreviation == "/yanit\(index)" }) { index += 1 }
        let reply = ReadyReply(label: "Yeni yanıt", abbreviation: "/yanit\(index)", content: "")
        library.replies.insert(reply, at: 0)
        changed()
        return reply.id
    }

    /// Aynı metin zaten Hazır Yanıtlar'da mı (Payda metni ikinci kez aktarılmasın)?
    func existing(content: String) -> ReadyReply? {
        let needle = content.trimmingCharacters(in: .whitespacesAndNewlines)
        return library.replies.first { $0.content.trimmingCharacters(in: .whitespacesAndNewlines) == needle }
    }

    /// Payda metinlerini toplu aktarır. Kısayol ZORUNLU; biri geçersizse (boş, boşluklu, çakışan) hiçbiri eklenmez.
    /// Dönüş: her öğe için sorun (nil = geçerli).
    func importReplies(_ items: [(label: String, abbreviation: String, content: String)]) -> [ReadyReplyIssue?] {
        var probe = library
        var issues: [ReadyReplyIssue?] = []
        var added: [ReadyReply] = []
        for item in items {
            let reply = ReadyReply(label: item.label, abbreviation: item.abbreviation.trimmingCharacters(in: .whitespaces),
                                   content: item.content)
            let issue = probe.issue(for: reply)
            issues.append(issue)
            if issue == nil { probe.replies.append(reply); added.append(reply) }
        }
        guard issues.allSatisfy({ $0 == nil }), !added.isEmpty else { return issues }
        library.replies.insert(contentsOf: added, at: 0)
        _ = library.syncWithPayda(snippets)
        changed()
        return issues
    }

    /// Payda metinleri değişince aktarılmış yanıtlar da güncellenir. Metni değişecekse dosyanın önceki hâli yanına saklanır.
    @discardableResult
    func syncPayda(_ fresh: [PaydaSnippet]) -> Int {
        snippets = fresh
        guard loadError == nil else { return 0 }
        var next = library
        let updated = next.syncWithPayda(fresh)
        guard next != library else { return 0 }
        if !updated.isEmpty, let previous = try? Data(contentsOf: url) {
            try? previous.write(to: url.appendingPathExtension("onceki"), options: [.atomic])
        }
        library = next
        changed()
        if !updated.isEmpty { Self.log("Payda'da değişen \(updated.count) yanıt güncellendi") }
        return updated.count
    }

    func update(_ reply: ReadyReply) {
        guard let index = library.replies.firstIndex(where: { $0.id == reply.id }),
              library.replies[index] != reply else { return }
        var edited = reply
        edited.modifiedAt = Date()
        library.replies[index] = edited
        changed()
    }

    func delete(_ id: ReadyReply.ID) {
        library.replies.removeAll { $0.id == id }
        changed()
    }

    func setExpansionEnabled(_ enabled: Bool) {
        guard library.expansionEnabled != enabled else { return }
        library.expansionEnabled = enabled
        changed()
    }

    func preview(_ text: String) -> String {
        ReplyMatcher.simulate(typing: text, replies: library.activeReplies)
    }

    private func changed() {
        matcher.update(replies: library.activeReplies)
        scheduleSave()
    }

    private func scheduleSave() {
        saveWork?.cancel()
        let snapshot = library
        let target = url
        let work = DispatchWorkItem { [weak self] in
            do { try snapshot.save(to: target) } catch {
                Task { @MainActor in self?.loadError = "Yanıtlar kaydedilemedi: \(error.localizedDescription)" }
            }
        }
        saveWork = work
        DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + 0.4, execute: work)
    }

    // MARK: - Yazarken genişletme

    func resetInput() { matcher.reset() }

    /// Ortak musluktan gelen olay. `true`: olay yutulmalı (kısayolun son tuşu).
    func handle(_ type: CGEventType, event: CGEvent) -> Bool {
        guard !SyntheticInput.isSynthetic(event) else { return false }
        if expanding {
            if Date().timeIntervalSince(expansionStarted) > 2 {
                finishExpansion()
            } else if type == .keyDown || type == .keyUp {
                if let copy = event.copy() { heldEvents.append(copy) }
                return true
            }
        }
        guard let match = evaluate(type, event: event) else { return false }
        expand(match)
        return true
    }

    /// Olayı eşleştiriciden geçirir (sıfırlama/geri silme dahil). Kısayol tamamlandıysa eşleşmeyi döndürür.
    private func evaluate(_ type: CGEventType, event: CGEvent) -> ReplyMatch? {
        guard !matcher.isEmpty else { return nil }
        switch type {
        case .leftMouseDown, .rightMouseDown, .otherMouseDown:
            matcher.reset()
            return nil
        case .keyDown:
            break
        default:
            return nil
        }

        let flags = event.flags
        if flags.contains(.maskCommand) || flags.contains(.maskControl) { matcher.reset(); return nil }
        if NSWorkspace.shared.frontmostApplication?.bundleIdentifier == ownBundleID || IsSecureEventInputEnabled() {
            matcher.reset()
            return nil
        }

        let key = Int(event.getIntegerValueField(.keyboardEventKeycode))
        switch key {
        case kVK_Delete:
            matcher.backspace()
            return nil
        case kVK_ForwardDelete, kVK_Escape, kVK_LeftArrow, kVK_RightArrow, kVK_UpArrow, kVK_DownArrow,
             kVK_Home, kVK_End, kVK_PageUp, kVK_PageDown:
            matcher.reset()
            return nil
        case kVK_Return, kVK_ANSI_KeypadEnter:
            return matcher.type("\n")
        case kVK_Tab:
            return matcher.type("\t")
        default:
            break
        }

        let text = NSEvent(cgEvent: event)?.characters ?? ""
        guard !text.isEmpty, !text.unicodeScalars.contains(where: { $0.properties.generalCategory == .control }) else {
            return nil
        }
        return matcher.type(text)
    }

    /// Hızlı yazışta (özellikle WhatsApp gibi Catalyst uygulamalarında) kısayol harfleri hedefe henüz
    /// işlenmeden silme ve yapıştırma gelirse kısayolun bir kısmı metinde kalıyordu ("neistiyon" →
    /// "i Was chani…"). Bu yüzden adımlar aralıklı: önce harflerin işlenmesi beklenir, silmeler tek tek
    /// gönderilir, silmeler uygulanınca yapıştırılır; bu sırada basılan tuşlar bekletilip sonra gönderilir.
    private func expand(_ match: ReplyMatch) {
        let app = NSWorkspace.shared.frontmostApplication
        expanding = true
        expansionStarted = Date()
        heldEvents.removeAll()
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.05) { [weak self] in
            for _ in 0..<match.deleteCount {
                SyntheticInput.tap(key: CGKeyCode(kVK_Delete))
                usleep(7_000)
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.06) { [weak self] in
                self?.paste(match.content)
                switch match.trailing {
                case "\n"?: SyntheticInput.tap(key: CGKeyCode(kVK_Return))
                case "\t"?: SyntheticInput.tap(key: CGKeyCode(kVK_Tab))
                case let trailing?: SyntheticInput.type(trailing)
                case nil: break
                }
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.08) { [weak self] in self?.finishExpansion() }
            }
        }

        if let index = library.replies.firstIndex(where: { $0.id == match.replyID }) {
            library.replies[index].useCount += 1
            let title = library.replies[index].displayTitle
            lastExpansion = (title, app?.localizedName ?? "?", Date())
            onExpanded?(title, match.content)
            Self.log("“\(title)” genişletildi → \(app?.bundleIdentifier ?? "?") (yapıştırma, \(match.deleteCount) silme)")
            scheduleSave()
        }
    }

    /// Bekletilen kullanıcı tuşlarını sırayla gönderir (işaretli: eşleştirici onları ikinci kez saymaz).
    private func finishExpansion() {
        guard expanding else { return }
        expanding = false
        let events = heldEvents
        heldEvents.removeAll()
        matcher.reset()
        for (index, event) in events.enumerated() {
            // Bekletilen tuşlar içinde yeni bir kısayol tamamlanırsa o da genişletilir; kalanlar yine bekler.
            if let match = evaluate(event.type, event: event) {
                expand(match)
                heldEvents = Array(events[(index + 1)...])
                return
            }
            event.setIntegerValueField(.eventSourceUserData, value: SyntheticInput.marker)
            event.post(tap: .cghidEventTap)
        }
    }

    /// Yanıtı panoya koy, ⌘V, kısa süre sonra kullanıcının panosunu (tüm türleriyle) geri koy.
    private func paste(_ text: String) {
        let pasteboard = NSPasteboard.general
        let saved = SyntheticInput.snapshot(pasteboard)
        pasteboard.clearContents()
        pasteboard.setString(text, forType: .string)
        let ours = pasteboard.changeCount
        SyntheticInput.command(CGKeyCode(kVK_ANSI_V))
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.6) {
            // Bu arada kullanıcı yeni bir şey kopyaladıysa ona dokunma.
            guard pasteboard.changeCount == ours else { return }
            SyntheticInput.restore(saved, to: pasteboard)
        }
    }

    private static func log(_ line: String) {
        Raporlayici.shared.gunluk("yanitlar", line)
        let stamp = ISO8601DateFormatter().string(from: Date())
        let data = Data("\(stamp) \(line)\n".utf8)
        if let handle = try? FileHandle(forWritingTo: logURL) {
            handle.seekToEndOfFile()
            handle.write(data)
            try? handle.close()
        } else {
            try? data.write(to: logURL)
        }
    }
}
