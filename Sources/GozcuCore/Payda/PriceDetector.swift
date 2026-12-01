import Foundation

/// Yazılan metindeki SON fiyat: "55.-" (İsviçre yazımı → CHF), "55 CHF", "CHF 55", "55 Fr.", "55€", "€55",
/// "55 EUR", "55 TL", "₺55", "55 TRY" (→ TL), "$55", "55 USD". Para birimi işareti olmayan çıplak sayı fiyat sayılmaz.
public struct DetectedPrice: Equatable, Sendable {
    public let amount: Double
    public let currency: String
    /// Metinde bulunan hâli (ör. "55.-").
    public let evidence: String

    public init(amount: Double, currency: String, evidence: String) {
        self.amount = amount
        self.currency = currency
        self.evidence = evidence
    }
}

public enum PriceDetector {
    private static let number = #"(\d{1,6}(?:[.,]\d{3})*(?:[.,]\d{1,2})?)"#
    private static let suffix = try! NSRegularExpression(
        pattern: number + #"\s?(\.-|\.–|,-|,–|₺|€|\$|chf|fr\.?|eur|euro|tl|try|lira|usd)(?![a-zçğıöşü])"#,
        options: [.caseInsensitive])
    private static let prefix = try! NSRegularExpression(
        pattern: #"(?<![a-zçğıöşü])(₺|€|\$|chf|fr\.?|eur|tl|usd)\s?"# + number,
        options: [.caseInsensitive])

    public static func lastPrice(in text: String) -> DetectedPrice? {
        let range = NSRange(text.startIndex..., in: text)
        var candidates: [(location: Int, price: DetectedPrice)] = []
        for match in suffix.matches(in: text, range: range) {
            guard let amountRange = Range(match.range(at: 1), in: text), let markRange = Range(match.range(at: 2), in: text),
                  let whole = Range(match.range, in: text), let amount = parse(String(text[amountRange])) else { continue }
            candidates.append((match.range.location, DetectedPrice(amount: amount, currency: currency(String(text[markRange])), evidence: String(text[whole]))))
        }
        for match in prefix.matches(in: text, range: range) {
            guard let markRange = Range(match.range(at: 1), in: text), let amountRange = Range(match.range(at: 2), in: text),
                  let whole = Range(match.range, in: text), let amount = parse(String(text[amountRange])) else { continue }
            candidates.append((match.range.location, DetectedPrice(amount: amount, currency: currency(String(text[markRange])), evidence: String(text[whole]))))
        }
        return candidates.max { $0.location < $1.location }?.price
    }

    /// "1.250" → 1250, "55,50" → 55.5, "55.5" → 55.5.
    static func parse(_ raw: String) -> Double? {
        var text = raw
        let separators = text.filter { $0 == "." || $0 == "," }
        if let last = text.lastIndex(where: { $0 == "." || $0 == "," }) {
            let decimals = text.distance(from: text.index(after: last), to: text.endIndex)
            if decimals == 3 || separators.count > 1 && decimals == 3 {
                text.removeAll { $0 == "." || $0 == "," }          // binlik ayırıcı
            } else {
                let head = text[..<last].filter(\.isNumber)
                text = head + "." + text[text.index(after: last)...]
            }
        }
        return Double(text)
    }

    static func currency(_ mark: String) -> String {
        switch mark.lowercased() {
        case ".-", ".–", ",-", ",–", "chf", "fr", "fr.": return "CHF"
        case "€", "eur", "euro": return "EUR"
        case "$", "usd": return "USD"
        default: return "TL"   // Payda'nın para kodu (functions/lib/core.js PARALAR: TL, CHF, USD, EUR)
        }
    }
}
