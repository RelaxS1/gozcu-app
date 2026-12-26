import CoreGraphics
import Foundation

/// Telegram Web'in açık sohbeti sayfanın adresinden okunur (sayfa kaynağından doğrulandı): K sürümü kullanıcı adı varsa "#@ad",
/// yoksa "#kimlik" yazar; A sürümü her zaman "#kimlik" ya da "#kimlik_konu". Görünen ad benzersiz değildir, kimlik kişiye özeldir.
/// (Windows: Gozcu.Core/TelegramWeb.cs.)
public struct TelegramWeb: Equatable, Sendable {
    public var username: String?
    public var peerID: String?

    public init(username: String?, peerID: String?) {
        self.username = username
        self.peerID = peerID
    }

    /// Grup/kanal kimlikleri eksiyle başlar.
    public var isGroup: Bool { peerID?.hasPrefix("-") == true }

    /// Telegram Web sayfası değilse nil; sohbet seçili değilse iki alan da boş.
    public init?(url: String?) {
        guard let url, let parts = URLComponents(string: url), parts.scheme?.lowercased() == "https",
              parts.host?.lowercased() == "web.telegram.org" else { return nil }
        self.init(fragment: parts.fragment ?? "")
    }

    /// K sürümü (web.telegram.org/k): adres, kişinin kullanıcı adı varsa her zaman onu taşır.
    public static func isK(_ url: String?) -> Bool {
        TelegramWeb(url: url) != nil && url.flatMap { URLComponents(string: $0) }?.path.hasPrefix("/k") == true
    }

    public init(fragment: String) {
        let text = fragment.hasPrefix("#") ? String(fragment.dropFirst()) : fragment
        // "_" hem addaki karakter hem ayraçtır: adın tamamı alınır, yalnız sondaki "/…" ya da "?…" atılır.
        if let name = text.range(of: #"^@[A-Za-z][A-Za-z0-9_]{3,31}(?=$|[/?&])"#, options: .regularExpression) {
            self.init(username: String(text[name]), peerID: nil)
        } else {
            let peer = text.range(of: #"^-?[0-9]{3,20}(?=$|[_/?&])"#, options: .regularExpression)
            self.init(username: nil, peerID: peer.map { String(text[$0]) })
        }
    }

    /// Profildeki satırın etiketi (Telegram'ın kendi dil dosyaları).
    private static let labels: Set<String> = ["username", "kullanıcı adı", "kullanici adi", "benutzername", "nutzername", "nom d'utilisateur",
                                              "nom d’utilisateur", "nome utente", "nombre de usuario"]

    public static func isUsernameLabel(_ text: String) -> Bool {
        labels.contains(text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased())
    }

    /// Ad ile "Username" etiketi aynı profil satırında mı: aynı sol hiza, biri ötekinin hemen altında.
    public static func sameProfileRow(label: CGRect, name: CGRect) -> Bool {
        abs(label.minX - name.minX) <= label.height && abs(label.minY - name.minY) <= label.height * 2.5
    }

    /// Açık profildeki satır: etiket şart, mesajda geçen başka bir "@ad" alınmaz.
    public static func username(label: String, value: String) -> String? {
        guard isUsernameLabel(label), let name = TelegramName.parse(value, bare: true), !name.isEmpty else { return nil }
        return name
    }
}
