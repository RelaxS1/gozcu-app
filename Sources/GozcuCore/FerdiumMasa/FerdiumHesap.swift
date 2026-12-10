import Foundation

/// Ferdium kenar çubuğundaki bir hesabın (servisin) okunmamış durumu. Mesaj içeriği değil, yalnız rozet.
public struct FerdiumHesap: Equatable, Sendable, Codable, Identifiable {
    public let ad: String
    /// Rozetteki sayı (doğrudan okunmamış ileti); rozet yoksa 0.
    public let okunmamis: Int
    /// Sayısız nokta rozeti (dolaylı ileti ya da uyuyan servis). Tek başına masayı öne getirmez.
    public let nokta: Bool

    public var id: String { ad }

    /// Karar için tek sayı: sayılı rozet 2×sayı, yalnız nokta 1, rozet yok 0. Noktanın belirmesi de, sayının artması da
    /// (ve noktadan sayıya geçiş de) seviyeyi yükseltir. Ölçüldü: sahibin Ferdium'unda yeni iletiler hep nokta görünür.
    public var seviye: Int { okunmamis > 0 ? okunmamis * 2 : (nokta ? 1 : 0) }

    /// Dock rozetinin seviyesi ("3" → 6, "•" → 1, "" → 0).
    public static func seviye(dockRozeti: String) -> Int {
        if let sayi = FerdiumKenarOkuma.rozetSayisi(dockRozeti) { return sayi * 2 }
        return FerdiumKenarOkuma.noktaMi(dockRozeti) ? 1 : 0
    }

    public init(ad: String, okunmamis: Int = 0, nokta: Bool = false) {
        self.ad = ad
        self.okunmamis = okunmamis
        self.nokta = nokta
    }
}
