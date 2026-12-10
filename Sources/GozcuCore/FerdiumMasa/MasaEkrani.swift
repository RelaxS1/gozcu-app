import CoreGraphics

/// Masanın kurulacağı ekranı seçer.
public enum MasaEkrani {
    /// - ekranlar: ilk eleman birincil ekran (menü çubuğu olan).
    /// - tercih: kullanıcının seçtiği ekranın adı (yoksa otomatik).
    /// - ferdiumMerkezi: Ferdium penceresinin ortası (ekranlarla aynı düzlemde).
    /// Otomatik: Ferdium birincil olmayan bir ekrandaysa o; değilse birincil olmayan ilk ekran; tek ekranda birincil.
    public static func sec(_ ekranlar: [(ad: String, cerceve: CGRect)], tercih: String?, ferdiumMerkezi: CGPoint?) -> Int? {
        guard !ekranlar.isEmpty else { return nil }
        if let tercih, let i = ekranlar.firstIndex(where: { $0.ad == tercih }) { return i }
        if let merkez = ferdiumMerkezi, let i = ekranlar.indices.dropFirst().first(where: { ekranlar[$0].cerceve.contains(merkez) }) {
            return i
        }
        return ekranlar.count > 1 ? 1 : 0
    }
}
