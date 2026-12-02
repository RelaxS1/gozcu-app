import Foundation

/// Müşteri kartındaki "Geçmiş" satırları: alım ve görüşmeler tek listede, en yenisi üstte.
/// sahip: "satın aldıysa hangi hesaptan, hangi bankayı gördü — bunu da belirt".
public enum PaydaHistory {
    public struct Line: Equatable, Sendable, Identifiable {
        public enum Kind: Equatable, Sendable { case purchase, touch }
        public let kind: Kind
        public let atMs: Double
        public let account: String
        /// Görülen/ödenen banka; görüşmede banka görmediyse boş.
        public let bank: String
        /// Alımda tutar ("120 CHF"), görüşmede sonuç + ne istediği ("Almadı · cam istiyor").
        public let detail: String
        public var id: String { "\(kind == .purchase ? "a" : "g")-\(Int64(atMs))-\(account)" }

        public var bankText: String {
            if !bank.isEmpty { return bank }
            return kind == .purchase ? "banka yazılmamış" : "banka görmedi"
        }
    }

    public struct Purchase: Sendable {
        public let atMs: Double
        public let account: String
        public let bank: String
        public let amount: Double
        public let currency: String
        public init(atMs: Double, account: String, bank: String, amount: Double, currency: String) {
            self.atMs = atMs
            self.account = account
            self.bank = bank
            self.amount = amount
            self.currency = currency
        }
    }

    public static let outcomeNames = ["refused": "Almadı", "negative": "Olumsuz", "nofollow": "Dönmedi", "bought": "Aldı"]

    public static func lines(purchases: [Purchase], touches: [PaydaRisk.Touch], limit: Int = 5) -> [Line] {
        let bought = purchases.map { purchase in
            Line(kind: .purchase, atMs: purchase.atMs, account: purchase.account.isEmpty ? PaydaRisk.noAccount : purchase.account,
                 bank: purchase.bank, detail: amountText(purchase.amount, purchase.currency))
        }
        let talked = touches.map { touch in
            let outcome = outcomeNames[touch.outcome] ?? touch.outcome
            let want = touch.want.trimmingCharacters(in: .whitespaces)
            return Line(kind: .touch, atMs: touch.atMs, account: touch.account.isEmpty ? PaydaRisk.noAccount : touch.account,
                        bank: touch.bankSeen ? touch.bank : "",
                        detail: want.isEmpty || want == "Belirtmedi" ? outcome : "\(outcome) · \(want)")
        }
        return Array((bought + talked).sorted { $0.atMs > $1.atMs }.prefix(max(0, limit)))
    }

    static func amountText(_ amount: Double, _ currency: String) -> String {
        let rounded = amount.rounded() == amount ? String(Int64(amount)) : String(format: "%.2f", amount)
        return currency.isEmpty ? rounded : "\(rounded) \(currency)"
    }
}
