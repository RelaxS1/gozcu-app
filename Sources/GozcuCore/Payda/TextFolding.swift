import Foundation

/// Türkçe/Almanca metni karşılaştırma için sadeleştirir: küçük harf (tr), aksansız ("İş Bankası" → "is bankasi").
enum TextFolding {
    static let locale = Locale(identifier: "tr_TR")

    static func fold(_ text: String) -> String {
        text.lowercased(with: locale).folding(options: [.diacriticInsensitive, .caseInsensitive], locale: locale)
            .replacingOccurrences(of: "ı", with: "i")
    }

    /// `needle`, `haystack` içinde kelime sınırlarıyla geçiyorsa son geçişin başlangıç ofsetini döndürür.
    static func lastWordMatch(of needle: String, in haystack: String) -> Int? {
        let hay = Array(fold(haystack)), pin = Array(fold(needle).trimmingCharacters(in: .whitespaces))
        guard !pin.isEmpty, pin.count <= hay.count else { return nil }
        var index = hay.count - pin.count
        while index >= 0 {
            if Array(hay[index..<(index + pin.count)]) == pin {
                let before = index == 0 || !(hay[index - 1].isLetter || hay[index - 1].isNumber)
                let afterIndex = index + pin.count
                let after = afterIndex == hay.count || !(hay[afterIndex].isLetter || hay[afterIndex].isNumber)
                if before && after { return index }
            }
            index -= 1
        }
        return nil
    }
}
