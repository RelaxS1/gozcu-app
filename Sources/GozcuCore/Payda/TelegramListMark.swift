import Foundation

/// Telegram Web'in sohbet listesindeki satır kimin? Satır "#kimlik" adresli bir bağlantıdır; K sürümünde Gözcü'nün Ferdium'a koyduğu
/// `user.js` satırın sınıfına "gozcu-tg-<kimlik>-@ad" (kullanıcı adı yoksa "-yok") yazar. (Windows: Gozcu.Core/TelegramListMark.cs.)
public struct TelegramListMark: Equatable, Sendable {
    public let peerID: String
    public let username: String?
    /// Telegram'a soruldu: `username` boşsa kişinin kullanıcı adı gerçekten yok.
    public let checked: Bool
    /// Payda anahtarı: kullanıcı adı, adı olmadığı kesinse kimlik (`TelegramID`); bilinmiyorsa nil.
    public var key: String? { username ?? (checked ? TelegramID.key(peerID) : nil) }

    /// Grup, kanal, Telegram'ın kendi hesabı ya da sohbet satırı olmayan bağlantı → nil.
    public init?(url: String?, classes: [String]) {
        guard let web = TelegramWeb(url: url), let peer = web.peerID, !web.isGroup, peer != "777000" else { return nil }
        peerID = peer
        // Satır başka kişiye geçmiş ama işareti yenilenmemişse eski kişinin adı alınmaz.
        let prefix = "gozcu-tg-\(peer)-"
        let value = classes.first { $0.hasPrefix(prefix) }.map { String($0.dropFirst(prefix.count)) }
        let name = value.flatMap { TelegramName.parse($0) }
        username = name?.isEmpty == false ? name : nil
        checked = username != nil || value == "yok"
    }

    /// Satırın saati: "14:02" ya da 12 saatlik "2:02 PM" (yalnız "bugün yazışıldı mı" için; öğleden önce/sonra atılır).
    public static func clock(_ text: String) -> String? {
        let text = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard text.range(of: #"^\d{1,2}[:.]\d{2}(\s?[AaPp]\.?[Mm]\.?)?$"#, options: .regularExpression) != nil else { return nil }
        return String(text.prefix { $0.isNumber || $0 == ":" || $0 == "." })
    }
}
