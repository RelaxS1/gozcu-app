import Foundation

/// Payda'daki ortak hazır metin (`projects/{pid}/shared/content.snippets {kategori: [{title, body}]}`).
public struct PaydaSnippet: Equatable, Hashable, Sendable, Identifiable {
    public var category: String
    public var title: String
    public var body: String

    public init(category: String, title: String, body: String) {
        self.category = category
        self.title = title
        self.body = body
    }

    public var id: String { "\(category)\u{1F}\(title)\u{1F}\(body.prefix(64))" }
    public var displayTitle: String {
        let trimmed = title.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty ? String(body.split(whereSeparator: \.isNewline).first?.prefix(40) ?? "Metin") : trimmed
    }
}

/// Sohbette yazılana göre öne çıkarılacak metinler: banka adı yazıldıysa o bankanın IBAN'ı,
/// fiyat sorulduysa fiyat listesi. Yalnız kullanıcının KENDİ yazdıkları kullanılır.
public enum PaydaSnippetMatcher {
    static let priceWords = ["fiyat", "fiyatlar", "preis", "preise", "preisliste", "price", "prices", "liste"]

    public static func suggestions(_ snippets: [PaydaSnippet], typed: String, banks: [String], limit: Int = 3) -> [PaydaSnippet] {
        guard !snippets.isEmpty, !typed.isEmpty else { return [] }
        var result: [PaydaSnippet] = []
        if let bank = BankDetector.lastBank(in: typed, banks: banks) {
            let inTitle = snippets.filter { TextFolding.lastWordMatch(of: bank, in: $0.title) != nil }
            let inBody = snippets.filter { !inTitle.contains($0) && TextFolding.lastWordMatch(of: bank, in: $0.body) != nil }
            result += inTitle + inBody
        }
        let tail = String(typed.suffix(300))
        if priceWords.contains(where: { TextFolding.lastWordMatch(of: $0, in: tail) != nil }) {
            result += snippets.filter { snippet in
                !result.contains(snippet) && ["fiyat", "preis", "price"].contains { TextFolding.fold(snippet.title).contains($0) }
            }
        }
        return Array(result.prefix(limit))
    }
}

/// Hazır Yanıtlar'a aktarılan Payda metni için kısayol önerisi ("Ziraat IBAN" → "/ziraat").
public enum ReadyReplyShortcut {
    public static func suggest(for title: String, existing: Set<String>) -> String {
        let words = TextFolding.fold(title)
            .split(whereSeparator: { !($0.isLetter || $0.isNumber) })
            .map { String($0.prefix(10)) }
            .filter { !$0.isEmpty }
        var candidates: [String] = []
        if let first = words.first {
            candidates.append("/" + first)
            if words.count > 1 { candidates.append("/" + first + words[1]) }
        }
        if candidates.isEmpty { candidates = ["/metin"] }
        let base = candidates[0]
        if let free = candidates.first(where: { !existing.contains($0) }) { return free }
        var index = 2
        while existing.contains("\(base)\(index)") { index += 1 }
        return "\(base)\(index)"
    }
}
