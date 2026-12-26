import CoreGraphics

/// Sohbet listesinde ekranda görünen bir satır.
struct ChatListRow: Equatable {
    /// Satırda okunan numara ya da (Telegram) "@ad".
    let phone: String?
    /// Erişilebilirlik koordinatı (ana ekranın sol üstü köken).
    let frame: CGRect
    /// Son mesaj saati ("14:02") ya da gün ("dün"); okunamadıysa nil.
    let time: String?
    /// Telegram: kişi hafızasının anahtarı (`ChatIdentity.nameKey` ile aynı).
    var nameKey: String?
    /// Telegram: kullanıcı adı olmadığı kesin.
    var checked = false
    /// Etiketin biteceği yer (satırın solundan); nil ise satırın %81'i.
    var badgeEnd: CGFloat?
}
