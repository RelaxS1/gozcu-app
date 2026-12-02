import Foundation

/// Almanca duyarlı cümle düzeltme.
///
/// Kurallar:
/// - Her cümlenin ilk kelimesi büyük harfle başlar (metnin başı, `. ! ?` sonrası, satır sonu sonrası).
/// - Cümle ortasındaki kelimeler küçük harfe çevrilir: "Ich" → "ich".
/// - Nazik hitap zamirleri (Sie, Ihnen, Ihr…) olduğu gibi bırakılır; büyük harf kararı kullanıcınınkidir.
/// - Noktalama işaretleri silinir (`, . ; : ! ? " ' - ( ) …`). Cümle sınırı silinmeden önce hesaplanır.
/// - Boşluk ve satır sonları aynen korunur.
///
/// Sınır: Almanca isimler (Haus, Mann) küçük harfe çevrilir. İsim büyük harfi sözlük gerektirir; bu sürüm
/// yalnızca cümle başını ve zamir/hitap istisnalarını bilir.
public enum GermanSentenceFormatter {
    /// Büyük harfi kullanıcının yazdığı gibi bırakılan kelimeler (küçük harfle de yazılmış olabilir).
    public static let preservedWords: Set<String> = [
        "sie", "ihnen", "ihr", "ihre", "ihrem", "ihren", "ihrer", "ihres",
    ]

    public static func format(_ text: String) -> String {
        var output = ""
        var word = ""
        var atSentenceStart = true

        func flushWord() {
            guard !word.isEmpty else { return }
            let lower = word.lowercased()
            if preservedWords.contains(lower) {
                output += word
            } else if atSentenceStart {
                output += capitalized(lower)
            } else {
                output += lower
            }
            word = ""
            atSentenceStart = false
        }

        for character in text {
            if character.isLetter || character.isNumber {
                word.append(character)
            } else if character.isWhitespace {
                flushWord()
                output.append(character)
                if character.isNewline { atSentenceStart = true }
            } else {
                // Noktalama: kelimeyi bitirir; .!? cümle sınırıdır. Karakter silinir.
                flushWord()
                if ".!?".contains(character) { atSentenceStart = true }
            }
        }
        flushWord()
        return output
    }

    private static func capitalized(_ lowercased: String) -> String {
        guard let first = lowercased.first else { return lowercased }
        return first.uppercased() + lowercased.dropFirst()
    }
}
