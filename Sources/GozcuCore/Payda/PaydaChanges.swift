import Foundation

/// Payda'da yapılan değişikliği Gözcü'nün kendiliğinden fark etmesi: ne sıklıkla bakılacağı ve ne değiştiğinin
/// tek satırlık Türkçe özeti. Windows karşılığı `Gozcu.Core/PaydaChanges.cs` (aynı kurallar, aynı metin).
public enum PaydaChanges {
    /// Sohbet uygulaması ya da Gözcü öndeyken 20 sn; kimse bakmıyorken 2 dk (boşuna okuma yapılmasın).
    public static func interval(inUse: Bool) -> TimeInterval { inUse ? 20 : 120 }

    /// Zamanlayıcı birkaç saniye oynayabilir; pay bırakılmazsa bir tur atlanır ve 20 sn sessizce 40 sn olur.
    public static func isDue(last: Date, now: Date, inUse: Bool) -> Bool {
        now.timeIntervalSince(last) >= interval(inUse: inUse) - 5
    }

    /// Proje ayarlarındaki fark. Yalnız sıra değiştiyse boş döner (haber değeri yok).
    public static func describe(_ old: PaydaProjectConfig, _ new: PaydaProjectConfig) -> [String] {
        diff("hesap", old.accounts, new.accounts) + diff("banka", old.banks, new.banks)
            + diff("tür", old.saleCategories, new.saleCategories) + diff("üslup", old.tones, new.tones)
            + diff("fiyat listesi", old.priceListTitles, new.priceListTitles)
            + (old.name == new.name ? [] : ["proje adı \(new.name)"])
    }

    /// Hazır notlardaki fark: yeni, silinen ve METNİ değişen (ör. IBAN güncellendi) ayrı yazılır.
    public static func describe(_ old: [PaydaSnippet], _ new: [PaydaSnippet]) -> [String] {
        let before = bodies(old), after = bodies(new)
        let names = Array(Set(before.keys).union(after.keys)).sorted { ($0.title, $0.category) < ($1.title, $1.category) }
        let added = names.filter { before[$0] == nil }, removed = names.filter { after[$0] == nil }
        let edited = names.filter { before[$0] != nil && after[$0] != nil && before[$0] != after[$0] }
        return line("yeni hazır not", added.map(\.title)) + line("silinen hazır not", removed.map(\.title))
            + line("güncellenen hazır not", edited.map(\.title))
    }

    /// Ekranda görünecek cümle; değişiklik yoksa nil.
    public static func message(_ parts: [String]) -> String? {
        parts.isEmpty ? nil : "Payda’dan geldi: " + parts.joined(separator: " · ")
    }

    private struct Name: Hashable { let category: String; let title: String }

    private static func bodies(_ snippets: [PaydaSnippet]) -> [Name: [String]] {
        Dictionary(grouping: snippets) { Name(category: $0.category, title: $0.displayTitle) }.mapValues { $0.map(\.body).sorted() }
    }

    private static func diff(_ kind: String, _ old: [String], _ new: [String]) -> [String] {
        line("yeni \(kind)", new.filter { !old.contains($0) }) + line("silinen \(kind)", old.filter { !new.contains($0) })
    }

    private static func line(_ label: String, _ names: [String]) -> [String] {
        guard !names.isEmpty else { return [] }
        let shown = names.prefix(3).joined(separator: ", ")
        return ["\(label) \(shown)" + (names.count > 3 ? " +\(names.count - 3)" : "")]
    }
}
