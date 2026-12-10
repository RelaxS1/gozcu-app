import Foundation

/// Ferdium kenar çubuğu listesinin metinlerinden hesapları ve rozetleri çıkarır.
/// Ölçüldü (Ferdium 7.2.3): liste düz bir metin dizisidir; hesap adının hemen ardından (DOM sırası) rozet gelir,
/// rozet simgenin sağ üstünde, yani adın birkaç onluk nokta YUKARISINDA durur ("ad4@299 [•@263]").
public enum FerdiumKenarOkuma {
    public struct Metin: Equatable, Sendable {
        public let deger: String
        /// Ekran y'si (yukarıdan aşağı artar); bilinmiyorsa nil.
        public let y: Double?

        public init(_ deger: String, y: Double? = nil) {
            self.deger = deger
            self.y = y
        }
    }

    /// "12" ya da "99+" → sayı; rozet değilse nil.
    public static func rozetSayisi(_ metin: String) -> Int? {
        let t = metin.trimmingCharacters(in: .whitespacesAndNewlines)
        let rakamlar = t.hasSuffix("+") ? String(t.dropLast()) : t
        guard !rakamlar.isEmpty, rakamlar.count <= 5, rakamlar.allSatisfy({ $0.isASCII && $0.isNumber }) else { return nil }
        return Int(rakamlar)
    }

    public static func noktaMi(_ metin: String) -> Bool {
        ["•", "·", "●"].contains(metin.trimmingCharacters(in: .whitespacesAndNewlines))
    }

    public static func hesaplar(_ metinler: [Metin]) -> [FerdiumHesap] {
        var adlar: [(ad: String, y: Double?)] = []
        var rozetler: [(sayi: Int?, y: Double?, onceki: Int)] = []
        for metin in metinler {
            let deger = metin.deger.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !deger.isEmpty else { continue }
            if let sayi = rozetSayisi(deger) {
                rozetler.append((sayi, metin.y, adlar.count - 1))
            } else if noktaMi(deger) {
                rozetler.append((nil, metin.y, adlar.count - 1))
            } else {
                adlar.append((deger, metin.y))
            }
        }
        guard !adlar.isEmpty else { return [] }
        var sayilar = Array(repeating: 0, count: adlar.count)
        var noktalar = Array(repeating: false, count: adlar.count)
        let konumlu = adlar.allSatisfy { $0.y != nil }
        for rozet in rozetler {
            var hedef: Int
            if konumlu, let y = rozet.y {
                // Rozet kendi hesabının adının üstünde: y'si rozetinkinden büyük-eşit olan ilk ad.
                hedef = adlar.firstIndex { ($0.y ?? 0) >= y - 1 } ?? adlar.count - 1
            } else {
                hedef = max(rozet.onceki, 0)
            }
            hedef = min(max(hedef, 0), adlar.count - 1)
            if let sayi = rozet.sayi { sayilar[hedef] += sayi } else { noktalar[hedef] = true }
        }
        return adlar.indices.map { FerdiumHesap(ad: adlar[$0].ad, okunmamis: sayilar[$0], nokta: noktalar[$0]) }
    }

    /// "Ferdium - Sena - WhatsApp" → "Sena". Servis açık değilse (yalnız "Ferdium") nil.
    public static func hesapAdi(baslik: String) -> String? {
        let parcalar = baslik.components(separatedBy: " - ")
        guard parcalar.count >= 2, parcalar[0].trimmingCharacters(in: .whitespaces) == "Ferdium" else { return nil }
        let ad = parcalar[1].trimmingCharacters(in: .whitespaces)
        return ad.isEmpty ? nil : ad
    }

    /// Ferdium'un "Servisler" menüsünde `ad` hesabının öğesi: başlığı tam `ad` olan ve ⌘rakam kısayolu taşıyan öğe;
    /// kısayolsuzsa (10. hesaptan sonrası) en az iki bilinen hesap adının durduğu menüdeki öğe. Yoksa nil.
    /// Menü başlıkları dile göre değiştiği için menünün adına bakılmaz.
    public static func servisOgesi(menuler: [[(baslik: String, kisayol: String?)]], ad: String, hesaplar: Set<String>) -> (menu: Int, oge: Int)? {
        let hedef = ad.trimmingCharacters(in: .whitespaces)
        guard !hedef.isEmpty else { return nil }
        var yedek: (menu: Int, oge: Int)?
        for (m, ogeler) in menuler.enumerated() {
            for (o, oge) in ogeler.enumerated() where oge.baslik.trimmingCharacters(in: .whitespaces) == hedef {
                if let k = oge.kisayol, k.count == 1, k.first?.isNumber == true { return (m, o) }
                let bilinen = ogeler.filter { hesaplar.contains($0.baslik.trimmingCharacters(in: .whitespaces)) }.count
                if yedek == nil, bilinen >= 2 { yedek = (m, o) }
            }
        }
        return yedek
    }
}
