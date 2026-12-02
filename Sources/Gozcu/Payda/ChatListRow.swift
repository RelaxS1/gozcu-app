import CoreGraphics

/// Sohbet listesinde ekranda görünen bir satır.
struct ChatListRow: Equatable {
    let phone: String
    /// Erişilebilirlik koordinatı (ana ekranın sol üstü köken).
    let frame: CGRect
    /// Son mesaj saati ("14:02") ya da gün ("dün"); okunamadıysa nil.
    let time: String?
}
