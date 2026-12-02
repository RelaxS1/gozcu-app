import Foundation

/// Sohbet başlığı metni: WhatsApp "Ad Soyad, durum" ya da "+41 79 …, durum" yazar (yön işaretleriyle).
public enum ChatHeader {
    /// Virgülden önceki kısım, görünmez yön işaretleri atılmış.
    public static func subject(_ text: String) -> String {
        let marks = CharacterSet(charactersIn: "\u{200E}\u{200F}\u{202A}\u{202B}\u{202C}\u{2066}\u{2067}\u{2068}\u{2069}")
        let cleaned = String(String.UnicodeScalarView(text.unicodeScalars.filter { !marks.contains($0) }))
        return (cleaned.split(separator: ",", maxSplits: 1).first.map(String.init) ?? cleaned)
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
