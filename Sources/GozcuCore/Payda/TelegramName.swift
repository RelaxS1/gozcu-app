import Foundation

/// Telegram kullanıcı adı — Payda sunucusundaki `kullaniciAdi` (functions/lib/core.js) ve Windows `TelegramName` ile birebir aynı kural.
/// Telegram'da müşteri çoğu zaman numarasızdır, yalnız @ad ile tanınır.
public enum TelegramName {
    /// `nil` = kullanıcı adı yazımı değil (numara olabilir); `""` = kullanıcı adı yazılmak istenmiş ama geçersiz; `"@AliVeli"` = geçerli.
    /// Kabul: "@ad", "t.me/ad". Çıplak "ad" yalnız `bare` ile (elle yazılan kutu).
    public static func parse(_ raw: String, bare: Bool = false) -> String? {
        let visible = raw.prefix(120).unicodeScalars.filter { !isInvisible($0) }
        let text = String(String.UnicodeScalarView(visible)).trimmingCharacters(in: .whitespacesAndNewlines)
        if let prefix = text.range(of: #"^(https?://)?(www\.)?(t|telegram)\.me/"#, options: [.regularExpression, .caseInsensitive]) {
            var target = String(text[prefix.upperBound...])
            if target.range(of: #"^\+?[0-9]{8,15}$"#, options: .regularExpression) != nil { return nil }  // t.me/+4179… = numara
            if let end = target.firstIndex(where: { $0 == "?" || $0 == "#" }) { target = String(target[..<end]) }
            if target.hasSuffix("/") { target.removeLast() }
            if target.hasPrefix("@") { target.removeFirst() }
            return check(target)
        }
        if text.hasPrefix("@") { return check(String(text.dropFirst())) }
        return bare && isValid(text) ? "@" + text : nil
    }

    static func isValid(_ name: String) -> Bool {
        let scalars = Array(name.unicodeScalars)
        guard (4...32).contains(scalars.count), isLetter(scalars[0]) else { return false }
        return scalars.allSatisfy { isLetter($0) || ("0"..."9").contains($0) || $0 == "_" }
    }

    private static func check(_ name: String) -> String { isValid(name) ? "@" + name : "" }
    private static func isLetter(_ s: Unicode.Scalar) -> Bool { ("a"..."z").contains(s) || ("A"..."Z").contains(s) }

    private static func isInvisible(_ s: Unicode.Scalar) -> Bool {
        switch s.value {
        case 0x200B...0x200F, 0x202A...0x202E, 0x2060...0x2069, 0xFEFF: return true
        default: return false
        }
    }
}
