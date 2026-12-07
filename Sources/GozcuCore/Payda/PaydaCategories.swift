import Foundation

/// Formdaki "ne aldı / ne istedi" seçenekleri — Payda'nın AYNASI (sahip, 2026-12-07: "Gözcü'deki Payda, Payda'nın aynası
/// olmalı; Payda'daki seçenekleri alan müşteri ve almayan müşteri için gerekli yerlere koy").
///
/// Tek kaynak Payda projesinin kendi "Tür" listesi (`saleCats`); Gözcü kendi listesini tutmaz, Payda'da olmayan bir
/// seçenek göstermez. Payda web'in tek formunda da aynı liste hem satışta hem görüşmede "Tür" olarak çıkar:
/// - **Aldı (satış):** satılabilen türler, Payda sırasıyla. "Hiçbir şey gösterilmedi" talepleri (cam, buluşma) satış
///   olamaz, burada yoktur.
/// - **Almadı (görüşme):** önce o talepler (cam, buluşma), sonra kalan türler — almadan soran müşteri de onları ister.
/// - Payda'da hiç tür yoksa görüşmede Payda'nın kendi talep türü listesi çıkar (Payda web'de de o zaman o çıkar), satışta
///   tür sorulmaz.
public enum PaydaCategories {
    /// Görüşmedeki "Ne istedi?" seçeneği. `id` Payda türünün kendisi (kod listesinde "kod:<kod>"), `code` Payda talep kodu.
    public struct TouchOption: Equatable, Sendable {
        public let id: String
        public let label: String
        public let code: String

        public init(id: String, label: String, code: String) {
            self.id = id
            self.label = label
            self.code = code
        }
    }

    /// Aldı: satış kaydında seçilecek türler (Payda sırasıyla; cam/buluşma hariç).
    public static func saleOptions(paydaCategories: [String]) -> [String] {
        let categories = unique(paydaCategories)
        let sellable = categories.filter { !meansNothingShown(code: requestCode(for: $0)) }
        return sellable.isEmpty ? categories : sellable
    }

    /// Almadı: görüşmede "Ne istedi?" seçenekleri.
    public static func touchOptions(paydaCategories: [String]) -> [TouchOption] {
        let categories = unique(paydaCategories)
        guard !categories.isEmpty else {
            return PaydaRequest.options.map { TouchOption(id: "kod:" + $0.code, label: $0.label, code: $0.code) }
        }
        let requests = categories.filter { meansNothingShown(code: requestCode(for: $0)) }
        let rest = categories.filter { !meansNothingShown(code: requestCode(for: $0)) }
        return (requests + rest).map { TouchOption(id: $0, label: $0, code: requestCode(for: $0)) }
    }

    /// Sahip (2026-12-02): "Cam istiyor" ve "Buluşma istiyor" = hiçbir şey gösterilmedi. Banka "Görmedi", fiyat listesi
    /// "Göstermedim", sonuç "Almadı" olur (Payda'nın kendi "Cam istiyor" / "Buluşma istiyor" düğmeleriyle aynı kayıt).
    public static let nothingShownCodes = ["goruntulu", "bulusma"]
    public static func meansNothingShown(code: String) -> Bool { nothingShownCodes.contains(code) }

    /// Karttaki tek dokunuşların Payda'ya yazdığı "ne istiyor" metni — Payda web'deki aynı düğmelerin yazdığıyla aynı
    /// (`camIstiyor` / `bulusmaIstiyor`), böylece kayıt nereden girilirse girilsin Payda'da aynı görünür.
    public static func quickWant(code: String) -> String {
        switch code {
        case "goruntulu": return "cam istiyor · dümdüz konuşuldu"
        case "bulusma": return "buluşma istiyor"
        default: return PaydaRequest.label(code) ?? code
        }
    }

    /// Payda türü → Payda talep kodu (raporlarda sayılır). Payda'nın sözlüğünde karşılığı yoksa boş (Payda da öyle yazar).
    public static func requestCode(for label: String) -> String {
        let key = TextFolding.fold(label)
        if key.contains("cam") || key.contains("kamera") || key.contains("goruntulu") { return "goruntulu" }
        if key.contains("bulusma") { return "bulusma" }
        if key.contains("sesli") { return "sesli" }
        if key == "sexchat" { return "sohbet" }
        return PaydaRequest.code(forCategory: label) ?? ""
    }

    private static func unique(_ names: [String]) -> [String] {
        var seen = Set<String>()
        return names.compactMap { name in
            let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
            let key = TextFolding.fold(trimmed)
            guard !key.isEmpty, seen.insert(key).inserted else { return nil }
            return trimmed
        }
    }
}
