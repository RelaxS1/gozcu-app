import Foundation

/// Payda'nın "yazıldı ama almadı → ENGELLE" uyarısı; `functions/lib/musteri.js alimYokRiski` ile aynı kural
/// (docs/PAYDA-SOZLESME.md §5). Uyarıdır, engel değil: engeli insan koyar.
public enum PaydaRisk {
    public struct Touch: Equatable, Sendable {
        public let account: String
        public let outcome: String
        public let want: String
        public let atMs: Double
        public let bankSeen: Bool
        public let bank: String
        public init(account: String, outcome: String, want: String, atMs: Double, bankSeen: Bool = false, bank: String = "") {
            self.account = account
            self.outcome = outcome
            self.want = want
            self.atMs = atMs
            self.bankSeen = bankSeen
            self.bank = bank
        }
    }

    public struct Result: Equatable, Sendable {
        public let warn: Bool
        public let accounts: [String]
        public let reason: String
    }

    public static let noAccount = "Hesapsız"

    public static func evaluate(count: Int, purchaseCount: Int, touches: [Touch], threshold: Int) -> Result {
        let bought = count > 0 || purchaseCount > 0
        let boughtAccounts = Set(touches.filter { $0.outcome == "bought" }.map { $0.account.isEmpty ? noAccount : $0.account })
        let accounts = Array(Set(touches.filter { $0.outcome != "bought" }.map { $0.account.isEmpty ? noAccount : $0.account })
            .subtracting(boughtAccounts)).sorted()
        let latest = touches.filter { !$0.want.isEmpty }.max { $0.atMs < $1.atMs }
        return Result(warn: !bought && threshold > 0 && accounts.count >= threshold, accounts: accounts, reason: latest?.want ?? "")
    }
}
