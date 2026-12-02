import Foundation

/// Sohbet listesindeki bir kişinin Payda'ya göre durumu (sahip: "kim müşteri, kim boş yapıyor, hangisini doldurmadık").
public enum PaydaListStatus: Equatable, Sendable {
    case customer(purchases: Int)
    case timeWaster(accounts: Int)
    case blockSuggested(accounts: Int)
    case blocked
    case fraud
    case new

    public var label: String {
        switch self {
        case .customer(let count): return "Müşteri · \(count)"
        case .timeWaster: return "Boş yapıyor"
        case .blockSuggested: return "ENGELLE"
        case .blocked: return "Engelli"
        case .fraud: return "DOLANDIRICI"
        case .new: return "Yeni"
        }
    }

    public static func classify(exists: Bool, count: Int, purchaseCount: Int, touches: [PaydaRisk.Touch],
                                blocked: Bool, fraud: Bool = false, threshold: Int) -> PaydaListStatus {
        guard exists else { return .new }
        if fraud { return .fraud }
        if blocked { return .blocked }
        if count > 0 || purchaseCount > 0 { return .customer(purchases: max(count, purchaseCount)) }
        let risk = PaydaRisk.evaluate(count: count, purchaseCount: purchaseCount, touches: touches, threshold: threshold)
        if risk.warn { return .blockSuggested(accounts: risk.accounts.count) }
        if !touches.isEmpty { return .timeWaster(accounts: risk.accounts.count) }
        return .new
    }

    /// Listede son mesaj saati "14:02" gibiyse sohbet bugün; Payda'da bugün kayıt (satış/görüşme) yoksa
    /// "Doldurulmadı" işareti gösterilir.
    public static func needsEntry(rowTime: String?, lastRecordMs: Double?, now: Date = Date(), calendar: Calendar = .current) -> Bool {
        guard let rowTime, rowTime.range(of: #"^\d{1,2}[:.]\d{2}$"#, options: .regularExpression) != nil else { return false }
        guard let lastRecordMs else { return true }
        return !calendar.isDate(Date(timeIntervalSince1970: lastRecordMs / 1000), inSameDayAs: now)
    }
}
