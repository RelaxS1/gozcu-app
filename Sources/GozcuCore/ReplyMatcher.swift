import Foundation

/// Eşleşme olduğunda yapılacak iş.
public struct ReplyMatch: Equatable, Sendable {
    public let replyID: UUID
    public let content: String
    /// Hedef uygulamaya zaten ulaşmış, silinmesi gereken karakter sayısı.
    public let deleteCount: Int
    /// İçerikten sonra yeniden yazılacak sonlandırıcı (ertelenmiş eşleşmede yutulan boşluk, satır sonu vb.).
    public let trailing: String?
}

/// Yazılan karakterleri izleyip kısayolu yakalayan saf eşleştirici.
///
/// Karakterler tuş kodundan değil, klavye düzeninin ürettiği gerçek metinden gelir; böylece Türkçe
/// klavyede `/` (⇧7) ya da `ş` doğru okunur.
///
/// Kurallar:
/// - Kısayol, önünde harf/rakam yoksa eşleşir (kelime içinde tetiklenmez).
/// - Son karakter yazıldığı anda tetiklenir; o tuş yutulur, önceki karakterler silinir.
/// - Bir kısayol başka bir kısayolun başıysa (`/kap` ve `/kapat`) kısa olan, ardından boşluk/noktalama
///   gelince tetiklenir; o sonlandırıcı içerikten sonra yeniden yazılır.
/// - Büyük/küçük harfe duyarlıdır.
public struct ReplyMatcher {
    private struct Entry {
        let abbreviation: String
        let id: UUID
        let content: String
    }

    public static let capacity = 80

    private var entries: [Entry] = []
    private var buffer: [Character] = []
    private var pending: (entry: Entry, end: Int)?

    public init(replies: [ReadyReply] = []) { update(replies: replies) }

    public mutating func update(replies: [ReadyReply]) {
        entries = replies.map { Entry(abbreviation: $0.abbreviation, id: $0.id, content: $0.content) }
            .sorted { $0.abbreviation.count > $1.abbreviation.count }
        pending = nil
    }

    public var isEmpty: Bool { entries.isEmpty }

    public mutating func reset() {
        buffer.removeAll(keepingCapacity: true)
        pending = nil
    }

    public mutating func backspace() {
        if !buffer.isEmpty { buffer.removeLast() }
        if let pending, buffer.count < pending.end { self.pending = nil }
    }

    public static func isBoundary(_ character: Character) -> Bool {
        !(character.isLetter || character.isNumber)
    }

    /// Bir tuşun ürettiği metni işler. Eşleşme dönerse tetikleyen tuş hedefe gönderilmemelidir.
    public mutating func type(_ text: String) -> ReplyMatch? {
        guard !entries.isEmpty else { return nil }
        var result: ReplyMatch?
        for character in text {
            result = append(character)
            if result != nil { break }
        }
        return result
    }

    private mutating func append(_ character: Character) -> ReplyMatch? {
        buffer.append(character)
        if buffer.count > Self.capacity {
            let overflow = buffer.count - Self.capacity
            buffer.removeFirst(overflow)
            if let current = pending {
                pending = current.end - overflow > 0 ? (current.entry, current.end - overflow) : nil
            }
        }

        if let exact = longestExactMatch() {
            if entries.contains(where: { $0.abbreviation.count > exact.abbreviation.count
                                         && $0.abbreviation.hasPrefix(exact.abbreviation) }) {
                pending = (exact, buffer.count)
                return nil
            }
            reset()
            return ReplyMatch(replyID: exact.id, content: exact.content,
                              deleteCount: exact.abbreviation.count - 1, trailing: nil)
        }

        guard let current = pending else { return nil }
        let start = current.end - current.entry.abbreviation.count
        let tail = String(buffer[max(0, start)...])
        if entries.contains(where: { $0.abbreviation.hasPrefix(tail) }) { return nil }
        if Self.isBoundary(character) {
            reset()
            return ReplyMatch(replyID: current.entry.id, content: current.entry.content,
                              deleteCount: current.entry.abbreviation.count, trailing: String(character))
        }
        pending = nil
        return nil
    }

    /// Boş bir alana `text` yazılsaydı genişletmeden sonra ortaya çıkacak metin (arayüzdeki "Dene" kutusu için).
    public static func simulate(typing text: String, replies: [ReadyReply]) -> String {
        var matcher = ReplyMatcher(replies: replies)
        var output: [Character] = []
        for character in text {
            if character == "\u{8}" {  // geri silme
                if !output.isEmpty { output.removeLast() }
                matcher.backspace()
                continue
            }
            if let match = matcher.type(String(character)) {
                output.removeLast(min(match.deleteCount, output.count))
                output.append(contentsOf: match.content)
                if let trailing = match.trailing { output.append(contentsOf: trailing) }
            } else {
                output.append(character)
            }
        }
        return String(output)
    }

    private func longestExactMatch() -> Entry? {
        for entry in entries {
            let count = entry.abbreviation.count
            guard count <= buffer.count else { continue }
            let start = buffer.count - count
            guard String(buffer[start...]) == entry.abbreviation else { continue }
            if start > 0, !Self.isBoundary(buffer[start - 1]) { continue }
            return entry
        }
        return nil
    }
}
