import Foundation
import GozcuCore

/// Payda müşteri kartının (`projects/{pid}/customers/{tel}`) Gözcü'de gösterilen özeti.
struct PaydaCustomer: Equatable {
    struct Purchase: Equatable {
        let atMs: Double
        let category: String
        let account: String
        let bank: String
        let amount: Double
        let currency: String
        let amountTry: Double
    }

    typealias Touch = PaydaRisk.Touch

    let phone: String
    let count: Int
    let totalTry: Double
    let lastAtMs: Double?
    let accounts: [String]
    let note: String
    let purchases: [Purchase]
    let touches: [Touch]
    let blocked: Bool
    /// Payda'da "Dolandırıcı" olarak işaretli (her zaman engelle birlikte gelir).
    let fraud: Bool
    let blockNote: String
    let blockedByName: String
    let redLine: String?

    /// Kartın "Geçmiş" bölümü: hangi hesap, hangi banka (alım ve görüşmeler).
    func history(limit: Int = 5) -> [PaydaHistory.Line] {
        PaydaHistory.lines(purchases: purchases.map {
            PaydaHistory.Purchase(atMs: $0.atMs, account: $0.account, bank: $0.bank, amount: $0.amount, currency: $0.currency)
        }, touches: touches, limit: limit)
    }

    init(phone: String, fields: [String: Any]) {
        self.phone = phone
        count = Int(FirestoreValue.number(fields["count"]))
        totalTry = FirestoreValue.number(fields["totalTry"])
        let last = FirestoreValue.number(fields["lastAt"])
        lastAtMs = last > 0 ? last : nil
        accounts = FirestoreValue.names(fields["accounts"])
        note = fields["note"] as? String ?? ""
        purchases = (fields["purchases"] as? [Any] ?? []).compactMap { item in
            guard let map = item as? [String: Any] else { return nil }
            return Purchase(atMs: FirestoreValue.number(map["atMs"]), category: map["cat"] as? String ?? "",
                            account: map["acc"] as? String ?? "", bank: map["bank"] as? String ?? "",
                            amount: FirestoreValue.number(map["amount"]), currency: map["cur"] as? String ?? "",
                            amountTry: FirestoreValue.number(map["amountTry"]))
        }
        touches = (fields["touches"] as? [Any] ?? []).compactMap { item in
            guard let map = item as? [String: Any] else { return nil }
            return Touch(account: map["acc"] as? String ?? "", outcome: map["outcome"] as? String ?? "",
                         want: map["want"] as? String ?? "", atMs: FirestoreValue.number(map["atMs"]),
                         bankSeen: map["bankSeen"] as? Bool ?? false, bank: map["bank"] as? String ?? "")
        }
        blocked = fields["blocked"] as? Bool ?? false
        let rawNote = fields["blockNote"] as? String ?? ""
        let fraudNote = fields["fraudNote"] as? String ?? ""
        // Eski Payda `fraud` alanını yazmaz: Gözcü'nün "DOLANDIRICI · …" notu da işarettir.
        fraud = PaydaFraud.isFraud(flag: fields["fraud"] as? Bool ?? false, blocked: blocked, note: rawNote)
        blockNote = PaydaFraud.displayNote(fraud && !fraudNote.isEmpty ? fraudNote : rawNote)
        let fraudBy = fields["fraudByName"] as? String ?? ""
        blockedByName = fraud && !fraudBy.isEmpty ? fraudBy : (fields["blockedByName"] as? String ?? "")
        redLine = ((fields["aiProfil"] as? [String: Any])?["kirmiziCizgi"] as? String).flatMap { $0 == "yok" ? nil : $0 }
    }

    /// Payda'nın "yazıldı ama almadı → ENGELLE" uyarısı (sunucuyla aynı kural).
    func noPurchaseRisk(threshold: Int) -> PaydaRisk.Result {
        PaydaRisk.evaluate(count: count, purchaseCount: purchases.count, touches: touches, threshold: threshold)
    }
}
