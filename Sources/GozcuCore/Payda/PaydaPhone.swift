import Foundation

/// Payda'nın müşteri anahtarı: `functions/lib/core.js` → `normPhone(v) = str(v, 30).replace(/[^\d+]/g, "").slice(0, 20)`.
/// Müşteri kartı `projects/{pid}/customers/{normPhone(numara)}` belgesidir.
public enum PaydaPhone {
    /// Sohbet başlığından ya da kayıttan gelen değer: "@AliVeli" (Telegram) ya da numara. Geçersiz kullanıcı adı "" döner.
    public static func normalize(_ raw: String) -> String {
        if let name = TelegramName.parse(raw) { return name }
        let limited = String(raw.prefix(30))
        let kept = limited.unicodeScalars.filter { ("0"..."9").contains($0) || $0 == "+" }
        return String(String.UnicodeScalarView(kept).prefix(20))
    }

    /// Formda ELLE yazılan müşteri: numara, "@ad", "t.me/ad" ya da yalnız "ad". Ne numara ne geçerli ad ise "".
    public static func normalizeTyped(_ raw: String) -> String { TelegramName.parse(raw, bare: true) ?? normalize(raw) }

    /// Bu müşteri Telegram kullanıcı adıyla mı kayıtlı?
    public static func isUsername(_ value: String?) -> Bool { value.flatMap { TelegramName.parse($0) }?.isEmpty == false }

    /// Ekranda kısa, günlükte kişisel veri taşımayan yazım: "…33" ya da "@…li".
    public static func mask(_ phone: String, digits: Int = 4) -> String {
        isUsername(phone) ? "@…" + phone.suffix(2) : "…" + phone.suffix(digits)
    }

    /// Ekranda görünen metin bir telefon numarası mı (sohbet başlığı için)? Normalize edilmiş hâlini döndürür.
    public static func detect(in text: String) -> String? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard trimmed.count <= 24,
              trimmed.allSatisfy({ $0.isNumber || " +-().\u{00A0}\u{202A}\u{202C}\u{200E}\u{200F}".contains($0) }) else { return nil }
        let normalized = normalize(trimmed)
        let digits = normalized.filter(\.isNumber).count
        guard (8...15).contains(digits), normalized.firstIndex(of: "+").map({ $0 == normalized.startIndex }) ?? true else { return nil }
        return normalized
    }

    /// Müşteri kartı belge kimliği — Payda `canonPhone` (functions/lib/core.js) ile birebir:
    /// yalnız rakamlar; "90" ile başlayan 12 hane ve "0" ile başlayan 11 hane → son 10 hane.
    /// (Emülatörde doğrulandı: `+41791234567` kartı `41791234567` belgesidir.)
    public static func canonical(_ raw: String) -> String {
        // Kullanıcı adı: "@aliveli" — Telegram büyük/küçük harf ayırmaz, "@" anahtarda kalır (numarayla çakışmaz).
        if let name = TelegramName.parse(raw) { return name.lowercased() }
        let digits = String(String(raw.prefix(30)).filter(\.isNumber).prefix(20))
        if digits.count == 12, digits.hasPrefix("90") { return String(digits.suffix(10)) }
        if digits.count == 11, digits.hasPrefix("0") { return String(digits.suffix(10)) }
        return digits
    }

    /// Kart aranacak belge kimlikleri. "0041…" Payda'da ayrı kart olduğu için o biçim de denenir.
    public static func lookupCandidates(_ raw: String) -> [String] {
        let canonical = canonical(raw)
        guard !canonical.isEmpty else { return [] }
        var result = [canonical]
        if canonical.hasPrefix("@") { return result }
        if canonical.hasPrefix("00") { result.append(String(canonical.dropFirst(2))) } else if canonical.count > 10 { result.append("00" + canonical) }
        return result
    }
}
