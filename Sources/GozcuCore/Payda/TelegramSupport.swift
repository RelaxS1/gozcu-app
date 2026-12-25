import Foundation

/// Karşıdaki Payda sürümü Telegram kullanıcı adını müşteri anahtarı olarak tanıyor mu? Soru, hesabı BOŞ bir görüşme kaydıdır:
/// her iki sürüm de reddeder, hiçbir şey yazılmaz. Eski sürüm "numara geçersiz", yenisi "hangi hesap" der.
/// Windows karşılığı `Gozcu.Core/TelegramSupport.cs`.
public enum TelegramSupport {
    /// Rakamsız: eski Payda bundan numara çıkaramaz, kesin reddeder.
    public static let probe = "@gozcudenetim"
    public static let notYet = "Payda’nın şu anki sürümü Telegram kullanıcı adını tanımıyor; kayıt gönderilmedi (Payda güncellenince açılır). Şimdilik telefon numarası yaz."

    public static func accepted(_ error: String) -> Bool { error.hasPrefix("Hangi hesap") }
    public static func refused(_ error: String) -> Bool { error.hasPrefix("Geçerli numara") }

    /// Gönderilecek kayıt müşteri olarak kullanıcı adı mı taşıyor (görüşme/engel/hatırlatma: phone, satış: customerPhone).
    public static func carriesUsername(_ data: [String: Any]) -> Bool {
        isUsername(data["phone"]) || isUsername((data["data"] as? [String: Any])?["customerPhone"])
    }

    private static func isUsername(_ value: Any?) -> Bool { (value as? String)?.hasPrefix("@") == true }
}
