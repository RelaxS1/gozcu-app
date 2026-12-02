import Foundation

/// "Dolandırıcı" işareti. Payda'nın yeni sürümü `fraud: true` alanını yazar; eski sürüm yalnız engeller ve notu saklar.
/// Gözcü notu "DOLANDIRICI · …" diye başlatır: işaret Payda güncellenmeden de her kartta (Mac, Windows) ve
/// Payda'nın kendi ekranında (engel notunda) tanınır.
public enum PaydaFraud {
    public static let marker = "DOLANDIRICI"

    /// Payda'ya giden engel notu: işaretle başlar (zaten başlıyorsa olduğu gibi kalır).
    public static func note(_ text: String) -> String {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if hasMarker(trimmed) { return trimmed }
        return trimmed.isEmpty ? marker : "\(marker) · \(trimmed)"
    }

    public static func hasMarker(_ note: String) -> Bool {
        TextFolding.fold(note.trimmingCharacters(in: .whitespaces)).hasPrefix("dolandirici")
    }

    /// Yeni Payda alanı ya da (eski Payda'da) engel notundaki işaret.
    public static func isFraud(flag: Bool, blocked: Bool, note: String) -> Bool {
        flag || (blocked && hasMarker(note))
    }

    /// Kartta gösterilecek not: baştaki işaret ve ayraç atılır ("DOLANDIRICI · sahte dekont" → "sahte dekont").
    public static func displayNote(_ note: String) -> String {
        let trimmed = note.trimmingCharacters(in: .whitespaces)
        guard hasMarker(trimmed) else { return note }
        return String(trimmed.dropFirst(marker.count).drop { " ·:-—–".contains($0) })
    }
}
