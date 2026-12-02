import Foundation

/// Canlı döviz kuru — Payda web istemcisinin `fetchRates` davranışının aynısı:
/// ana kaynak exchangerate-api.com (TRY bazlı, ters çevrilir), yedek frankfurter.dev (birim başına).
/// Kur alınamazsa döviz satışı GÖNDERİLMEZ (Payda sunucusu eksik kuru sessizce 1 sayıyor).
enum PaydaRates {
    struct Snapshot: Equatable {
        let rates: [String: Double]   // 1 birim = kaç TL
        let source: String
        let fetchedAt: Date
    }

    static let currencies = ["CHF", "USD", "EUR"]

    static func valid(_ rates: [String: Double]) -> Bool {
        !rates.isEmpty && currencies.allSatisfy { rates[$0].map { $0 > 0 && $0 <= 10_000 && $0.isFinite } ?? false }
    }

    static func fetch() async -> Snapshot? {
        let session = URLSession(configuration: .ephemeral)
        func json(_ url: String) async -> [String: Any]? {
            var request = URLRequest(url: URL(string: url)!)
            request.timeoutInterval = 8
            guard let (data, _) = try? await session.data(for: request) else { return nil }
            return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
        }
        if let body = await json("https://api.exchangerate-api.com/v4/latest/TRY"), let table = body["rates"] as? [String: Any] {
            var rates: [String: Double] = [:]
            for currency in currencies {
                if let value = (table[currency] as? NSNumber)?.doubleValue, value > 0 { rates[currency] = 1 / value }
            }
            if valid(rates) { return Snapshot(rates: rates, source: "exchangerate-api \(body["date"] as? String ?? "")", fetchedAt: Date()) }
        }
        var rates: [String: Double] = [:]
        for currency in currencies {
            if let body = await json("https://api.frankfurter.dev/v1/latest?base=\(currency)&symbols=TRY"),
               let value = ((body["rates"] as? [String: Any])?["TRY"] as? NSNumber)?.doubleValue, value > 0 {
                rates[currency] = value
            }
        }
        return valid(rates) ? Snapshot(rates: rates, source: "frankfurter", fetchedAt: Date()) : nil
    }
}
