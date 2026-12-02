import Foundation

/// Müşteri kartının yeri: ekranın bir KÖŞESİNE bağlı uzaklık. Kart büyüyüp küçülse de bağlı olduğu köşe yerinde kalır
/// (üst köşede aşağı, alt köşede yukarı uzar), böylece kart "yer değiştirip durmaz". Sürükleyip bırakınca en yakın
/// köşeye bağlanır; kenara `snap` kadar yaklaşmışsa kenara oturur. Mac ve Windows aynı kuralı kullanır.
///
/// Koordinatlar platformdan bağımsız: alan (ekranın kullanılabilir bölümü) içinde, SOL ÜSTTEN aşağı doğru ölçülür.
public struct CardPlacement: Codable, Equatable, Sendable {
    public enum Corner: String, Codable, CaseIterable, Sendable {
        case topLeft, topRight, bottomLeft, bottomRight
        public var isLeft: Bool { self == .topLeft || self == .bottomLeft }
        public var isTop: Bool { self == .topLeft || self == .topRight }
    }

    public var corner: Corner
    /// Kartın köşe tarafındaki kenarından ekran kenarına yatay uzaklık.
    public var dx: Double
    /// Kartın köşe tarafındaki kenarından ekran kenarına dikey uzaklık.
    public var dy: Double
    /// Kartın durduğu ekran (platformun ekran adı); bulunamazsa ana ekran.
    public var screen: String?

    public static let margin = 12.0
    public static let snap = 48.0
    public static let standard = CardPlacement(corner: .topRight, dx: margin, dy: margin, screen: nil)

    public init(corner: Corner, dx: Double, dy: Double, screen: String?) {
        self.corner = corner
        self.dx = dx
        self.dy = dy
        self.screen = screen
    }

    /// Kartın alan içindeki sol üst noktası (alanın sol üstüne göre). Kart alandan büyükse üstü/solu görünür kalır.
    public func origin(cardWidth: Double, cardHeight: Double, areaWidth: Double, areaHeight: Double) -> (x: Double, y: Double) {
        let x = corner.isLeft ? dx : areaWidth - cardWidth - dx
        let y = corner.isTop ? dy : areaHeight - cardHeight - dy
        return (Self.clamp(x, max(0, areaWidth - cardWidth)), Self.clamp(y, max(0, areaHeight - cardHeight)))
    }

    /// Sürükleyip bırakılan kartın yeni yeri. Boşluklar kartın alan kenarlarına uzaklığıdır (taşmışsa eksi olabilir).
    public static func dropped(left: Double, top: Double, right: Double, bottom: Double, screen: String?) -> CardPlacement {
        let corner: Corner
        switch (left <= right, top <= bottom) {
        case (true, true): corner = .topLeft
        case (false, true): corner = .topRight
        case (true, false): corner = .bottomLeft
        case (false, false): corner = .bottomRight
        }
        let horizontal = corner.isLeft ? left : right
        let vertical = corner.isTop ? top : bottom
        return CardPlacement(corner: corner, dx: settle(horizontal), dy: settle(vertical), screen: screen)
    }

    /// Kenara yakınsa (ya da taşmışsa) kenar payına oturur; değilse olduğu yerde kalır (tam piksel).
    static func settle(_ gap: Double) -> Double {
        gap < snap ? margin : gap.rounded()
    }

    static func clamp(_ value: Double, _ upper: Double) -> Double { min(max(value, 0), upper) }
}
