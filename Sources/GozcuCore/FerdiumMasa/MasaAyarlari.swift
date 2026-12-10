import CoreGraphics
import Foundation

/// Ferdium Masası ayarları (UserDefaults'ta JSON; eksik alanlar varsayılanla okunur).
public struct MasaAyarlari: Codable, Equatable, Sendable {
    public static let varsayilanCeviriAdresleri = ["https://translate.google.com/", "https://platform.supertext.com/de-CH/ai-translator"]

    public var acik = false
    /// Masanın ekranı (NSScreen adı); nil: otomatik (Ferdium'un durduğu yan ekran).
    public var ekranAdi: String?
    /// Ferdium hesap adı → klasör yolu.
    public var klasorler: [String: String] = [:]
    public var ceviriAdresleri = MasaAyarlari.varsayilanCeviriAdresleri
    /// Kullanıcının elle ayarladığı düzen (masa küçültülürken kaydedilir); nil: varsayılan.
    public var duzen: MasaDuzeni?
    public var bildirimdeAc = true
    /// Şeridin sol alt köşesi (Cocoa düzlemi); nil: yan ekranın sağ üstü.
    public var seritKonumu: CGPoint?

    public init() {}

    public func klasor(_ hesap: String?) -> URL? {
        guard let hesap, let yol = klasorler[hesap], !yol.isEmpty else { return nil }
        return URL(fileURLWithPath: yol, isDirectory: true)
    }

    enum CodingKeys: String, CodingKey { case acik, ekranAdi, klasorler, ceviriAdresleri, duzen, bildirimdeAc, seritKonumu }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        acik = try c.decodeIfPresent(Bool.self, forKey: .acik) ?? false
        ekranAdi = try c.decodeIfPresent(String.self, forKey: .ekranAdi)
        klasorler = try c.decodeIfPresent([String: String].self, forKey: .klasorler) ?? [:]
        ceviriAdresleri = try c.decodeIfPresent([String].self, forKey: .ceviriAdresleri) ?? Self.varsayilanCeviriAdresleri
        duzen = try c.decodeIfPresent(MasaDuzeni.self, forKey: .duzen)
        bildirimdeAc = try c.decodeIfPresent(Bool.self, forKey: .bildirimdeAc) ?? true
        seritKonumu = try c.decodeIfPresent(CGPoint.self, forKey: .seritKonumu)
    }
}
