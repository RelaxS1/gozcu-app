import Foundation

/// Hazır yanıt kitaplığı ve dosya biçimi.
///
/// Dosya: `~/Library/Application Support/Gozcu/HazirYanitlar.json`. İlk açılışta eski Hazır Yanıtlar
/// (SnipKey tabanlı) kitaplığı `~/Library/Application Support/HazirYanitlar/store.json` varsa içeri alınır;
/// eski dosyaya dokunulmaz.
public struct ReadyReplyLibrary: Codable, Equatable, Sendable {
    public var version: Int
    public var expansionEnabled: Bool
    public var replies: [ReadyReply]
    /// Eski kitaplık bir kez içeri alındı mı (yeniden alıp kopyalamamak için).
    public var importedLegacy: Bool

    public init(version: Int = 1, expansionEnabled: Bool = true, replies: [ReadyReply] = [], importedLegacy: Bool = false) {
        self.version = version
        self.expansionEnabled = expansionEnabled
        self.replies = replies
        self.importedLegacy = importedLegacy
    }

    public static var defaultURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/Gozcu/HazirYanitlar.json")
    }

    public static var legacyURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/HazirYanitlar/store.json")
    }

    // MARK: - Dosya

    /// Kitaplığı okur. Dosya yoksa boş kitaplık; bozuksa hata (sessizce silip üzerine yazmamak için).
    public static func load(from url: URL) throws -> ReadyReplyLibrary {
        guard FileManager.default.fileExists(atPath: url.path) else { return ReadyReplyLibrary() }
        let data = try Data(contentsOf: url)
        let decoder = JSONDecoder()
        return try decoder.decode(ReadyReplyLibrary.self, from: data)
    }

    public func save(to url: URL) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(self).write(to: url, options: [.atomic])
    }

    // MARK: - Eski kitaplık

    /// Eski SnipKey/Hazır Yanıtlar `store.json` içeriğinden yanıtları çıkarır. Gruplar düzleştirilir;
    /// kapalı gruptaki yanıtlar kapalı gelir.
    public static func importLegacy(data: Data) -> [ReadyReply] {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let groups = root["groups"] as? [[String: Any]] else { return [] }
        let iso = ISO8601DateFormatter()
        var result: [ReadyReply] = []
        for group in groups {
            let groupEnabled = group["enabled"] as? Bool ?? true
            for snippet in group["snippets"] as? [[String: Any]] ?? [] {
                guard let abbreviation = snippet["abbreviation"] as? String,
                      let content = snippet["content"] as? String,
                      !abbreviation.isEmpty, !content.isEmpty else { continue }
                let id = (snippet["id"] as? String).flatMap(UUID.init(uuidString:)) ?? UUID()
                let created = (snippet["createdAt"] as? String).flatMap(iso.date(from:)) ?? Date()
                let modified = (snippet["modifiedAt"] as? String).flatMap(iso.date(from:)) ?? created
                result.append(ReadyReply(
                    id: id,
                    label: snippet["label"] as? String ?? "",
                    abbreviation: abbreviation,
                    content: content,
                    enabled: groupEnabled && (snippet["enabled"] as? Bool ?? true),
                    createdAt: created,
                    modifiedAt: modified))
            }
        }
        return result
    }

    /// Eski yanıtları ekler; aynı kimlikli ya da aynı kısayollu olanları atlar. Eklenen sayısını döndürür.
    @discardableResult
    public mutating func merge(legacy: [ReadyReply]) -> Int {
        var added = 0
        for reply in legacy where !replies.contains(where: { $0.id == reply.id || $0.abbreviation == reply.abbreviation }) {
            replies.append(reply)
            added += 1
        }
        importedLegacy = true
        return added
    }

    // MARK: - Payda eşitlemesi

    /// Payda'dan aktarılmış yanıtları Payda'daki güncel metne çeker (banka/IBAN ya da fiyat değişince kısayol eskisini yapıştırmasın).
    /// Kullanıcının burada kendi değiştirdiği yanıta dokunulmaz; Payda'da silinen metnin yanıtı kalır. Bağı olmayan yanıt yalnız
    /// metni Payda'dakiyle aynıysa bağlanır (eski SnipKey yanıtları başlık benzerliğiyle ezilmesin). Dönüş: metni değişen yanıtlar.
    public mutating func syncWithPayda(_ snippets: [PaydaSnippet]) -> [ReadyReply] {
        func trim(_ text: String?) -> String { (text ?? "").trimmingCharacters(in: .whitespacesAndNewlines) }
        var updated: [ReadyReply] = []
        for index in replies.indices {
            var reply = replies[index]
            let named = snippets.filter { $0.category == reply.paydaCategory && $0.displayTitle == reply.paydaTitle }
            let known = trim(reply.paydaBody ?? reply.content)
            // Başlık/kategori değiştiyse ya da aynı başlıktan iki tane varsa: metni aynı olan.
            guard let target = named.count == 1 ? named[0] : snippets.first(where: { trim($0.body) == known }) else { continue }
            let untouched = trim(reply.content) == known
            if let old = reply.paydaTitle, reply.label == old { reply.label = target.displayTitle }
            reply.paydaCategory = target.category
            reply.paydaTitle = target.displayTitle
            reply.paydaBody = target.body
            if untouched, trim(reply.content) != trim(target.body) {
                reply.content = target.body
                updated.append(reply)
            }
            replies[index] = reply
        }
        return updated
    }

    // MARK: - Doğrulama

    public func issue(for reply: ReadyReply) -> ReadyReplyIssue? {
        let abbreviation = reply.abbreviation
        if abbreviation.isEmpty { return .emptyAbbreviation }
        if abbreviation.contains(where: { $0.isWhitespace }) { return .whitespaceInAbbreviation }
        if abbreviation.count < 2 { return .tooShort }
        if let other = replies.first(where: { $0.id != reply.id && $0.abbreviation == abbreviation }) {
            return .duplicate(other.displayTitle)
        }
        if reply.content.isEmpty { return .emptyContent }
        return nil
    }

    /// Eşleştiricinin kullanacağı etkin ve geçerli kısayollar.
    public var activeReplies: [ReadyReply] {
        guard expansionEnabled else { return [] }
        return replies.filter { $0.enabled && issue(for: $0) == nil }
    }
}
