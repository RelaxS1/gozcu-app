import CoreGraphics

/// Yan ekrandaki çalışma düzeni: Ferdium, çeviri (Safari) ve hesap klasörü pencerelerinin yerleri.
/// Koordinatlar erişilebilirlik düzlemindedir: birincil ekranın sol üstü (0,0), y aşağı doğru artar.
public struct MasaDuzeni: Codable, Equatable, Sendable {
    public var ferdium: CGRect
    public var ceviri: CGRect
    public var klasor: CGRect

    public init(ferdium: CGRect, ceviri: CGRect, klasor: CGRect) {
        self.ferdium = ferdium
        self.ceviri = ceviri
        self.klasor = klasor
    }

    /// Varsayılan: Ferdium ana ekrana yakın yarıda, öbür yarıda üstte çeviri, altta klasör
    /// (sahibin elle kurduğu düzen: Ferdium sağda, Safari sol üstte, Finder sol altta).
    public static func varsayilan(alan: CGRect, ferdiumSagda: Bool = true, bosluk: CGFloat = 6,
                                  ceviriPayi: CGFloat = 0.62) -> MasaDuzeni {
        let alan = alan.integral
        let yarim = ((alan.width - bosluk) / 2).rounded(.down)
        let ferdiumX = ferdiumSagda ? alan.maxX - yarim : alan.minX
        let digerX = ferdiumSagda ? alan.minX : alan.maxX - yarim
        let ceviriH = ((alan.height - bosluk) * min(max(ceviriPayi, 0.2), 0.8)).rounded(.down)
        return MasaDuzeni(
            ferdium: CGRect(x: ferdiumX, y: alan.minY, width: yarim, height: alan.height),
            ceviri: CGRect(x: digerX, y: alan.minY, width: yarim, height: ceviriH),
            klasor: CGRect(x: digerX, y: alan.minY + ceviriH + bosluk, width: yarim, height: alan.height - ceviriH - bosluk)
        )
    }

    /// Kayıtlı düzen bu alanda kullanılabilir mi: her pencerenin en az %80'i alanın içinde ve makul boyutta.
    public func sigar(_ alan: CGRect) -> Bool {
        [ferdium, ceviri, klasor].allSatisfy { r in
            guard r.width >= 240, r.height >= 160 else { return false }
            let kesisim = r.intersection(alan)
            return !kesisim.isNull && kesisim.width * kesisim.height >= r.width * r.height * 0.8
        }
    }

    /// Cocoa (sol alt kökenli) çerçeve ↔ erişilebilirlik düzlemi; dönüşüm kendi tersidir.
    /// Hesap pencereciği Payda kartına bağlıyken (Cocoa düzlemi): kartın hemen altı; altta yer yoksa hemen üstü.
    public static func kartaBagliKoken(kart: CGRect, alan: CGRect, boyut: CGSize, bosluk: CGFloat = 6) -> CGPoint {
        let alt = kart.minY - bosluk - boyut.height
        if alt >= alan.minY { return CGPoint(x: kart.minX, y: alt) }
        return CGPoint(x: kart.minX, y: min(kart.maxY + bosluk, alan.maxY - boyut.height))
    }

    /// Kart yokken pencereciğin yeri (Cocoa düzlemi): kullanılabilir alanın sağ üst köşesi.
    public static func koseKokeni(alan: CGRect, boyut: CGSize) -> CGPoint {
        CGPoint(x: alan.maxX - boyut.width - 12, y: alan.maxY - boyut.height - 8)
    }

    public static func cevir(_ r: CGRect, birincilYukseklik: CGFloat) -> CGRect {
        CGRect(x: r.minX, y: birincilYukseklik - r.maxY, width: r.width, height: r.height)
    }
}
