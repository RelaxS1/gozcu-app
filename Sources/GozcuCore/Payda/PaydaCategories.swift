import Foundation

/// Satış ve görüşme listelerini ayırır (sahip, 2026-11-29: "Satışta Sexchat, Fotoğraf, Video, Dominachat,
/// Dickrating ve Bahşiş olsun; kalanlar görüşme kısmında görünsün").
public enum PaydaCategories {
    public static let defaultSale = ["Sexchat", "Fotoğraf", "Video", "Dominachat", "Dickrating", "Bahşiş"]

    public struct SaleOption: Equatable, Sendable {
        public let name: String
        /// Payda projesinin satış kategorilerinde var mı (yoksa Payda satışı reddeder).
        public let definedInPayda: Bool
    }

    /// Görüşmedeki "Ne istiyor?" seçeneği: Payda talep kodu ya da Payda'daki satış dışı kategori.
    public struct TouchOption: Equatable, Sendable {
        public let id: String
        public let label: String
        public let code: String
    }

    public static func saleOptions(order: [String], paydaCategories: [String]) -> [SaleOption] {
        var seen = Set<String>()
        return order.compactMap { name in
            let key = TextFolding.fold(name)
            guard !key.isEmpty, seen.insert(key).inserted else { return nil }
            let match = paydaCategories.first { TextFolding.fold($0) == key }
            return SaleOption(name: match ?? name, definedInPayda: match != nil)
        }
    }

    /// Sahibin kararı (2026-11-29): görüşmede sırasıyla yalnız bu üçü; başka seçenek yok.
    public static let defaultTouch = ["Cam istiyor", "Buluşma", "Tek kullanımlık"]

    /// Görüşme seçenekleri; Payda talep koduna karşılığı olan eşlenir ("Cam istiyor" → görüntülü,
    /// "Buluşma" → buluşma), olmayan yalnız metin olarak gider (Payda `want` serbest metni kabul eder).
    public static func touchOptions(order: [String]) -> [TouchOption] {
        var seen = Set<String>()
        return order.compactMap { label in
            let key = TextFolding.fold(label)
            guard !key.isEmpty, seen.insert(key).inserted else { return nil }
            return TouchOption(id: "talep:" + label, label: label, code: requestCode(for: label))
        }
    }

    /// Sahip (2026-12-02): "Cam istiyor" ve "Buluşma istiyor" = hiçbir şey gösterilmedi. Banka "Görmedi", fiyat listesi
    /// "Göstermedim", sonuç "Almadı" olur (Payda'nın kendi "Cam istiyor" düğmesiyle aynı kayıt).
    public static let nothingShownCodes = ["goruntulu", "bulusma"]
    public static func meansNothingShown(code: String) -> Bool { nothingShownCodes.contains(code) }

    static func requestCode(for label: String) -> String {
        let key = TextFolding.fold(label)
        if key.contains("cam") || key.contains("goruntulu") { return "goruntulu" }
        if key.contains("bulusma") { return "bulusma" }
        if key.contains("sesli") { return "sesli" }
        return PaydaRequest.code(forCategory: label) ?? ""
    }
}
