/// Safari'de çeviri penceresini tanır: sekme başlıklarından biri Google Çeviri ya da Supertext ise.
public enum CeviriSekmesi {
    static let isaretler = ["supertext", "google çeviri", "google translate", "google übersetzer", "çeviri - google", "translate - google"]

    public static func ceviriMi(_ baslik: String) -> Bool {
        let kucuk = baslik.lowercased()
        return isaretler.contains { kucuk.contains($0) }
    }
}
