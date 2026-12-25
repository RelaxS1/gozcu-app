import Foundation

/// Tek bir hazır yanıt: yazılınca yerine metin konan kısayol.
public struct ReadyReply: Codable, Equatable, Identifiable, Sendable {
    public var id: UUID
    public var label: String
    public var abbreviation: String
    public var content: String
    public var enabled: Bool
    public var useCount: Int
    public var createdAt: Date
    public var modifiedAt: Date
    /// Payda'dan aktarıldıysa kaynağı: kategori, başlık ve en son eşitlenen metin. Elle eklenen yanıtta boş.
    public var paydaCategory: String?
    public var paydaTitle: String?
    public var paydaBody: String?

    public init(id: UUID = UUID(), label: String, abbreviation: String, content: String,
                enabled: Bool = true, useCount: Int = 0, createdAt: Date = Date(), modifiedAt: Date = Date()) {
        self.id = id
        self.label = label
        self.abbreviation = abbreviation
        self.content = content
        self.enabled = enabled
        self.useCount = useCount
        self.createdAt = createdAt
        self.modifiedAt = modifiedAt
    }

    /// Listede gösterilecek ad: başlık boşsa içeriğin ilk satırı.
    public var displayTitle: String {
        let trimmed = label.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty { return trimmed }
        let firstLine = content.split(whereSeparator: \.isNewline).first.map(String.init) ?? ""
        return firstLine.isEmpty ? "Adsız yanıt" : String(firstLine.prefix(48))
    }
}

/// Kısayol doğrulama sonucu. `nil` geçerli demektir.
public enum ReadyReplyIssue: Equatable, Sendable {
    case emptyAbbreviation
    case whitespaceInAbbreviation
    case tooShort
    case duplicate(String)
    case emptyContent

    public var message: String {
        switch self {
        case .emptyAbbreviation: return "Kısayol boş olamaz."
        case .whitespaceInAbbreviation: return "Kısayolda boşluk olamaz."
        case .tooShort: return "Kısayol en az 2 karakter olmalı."
        case .duplicate(let other): return "Bu kısayol “\(other)” yanıtında da kullanılıyor."
        case .emptyContent: return "Yanıt metni boş olamaz."
        }
    }
}
