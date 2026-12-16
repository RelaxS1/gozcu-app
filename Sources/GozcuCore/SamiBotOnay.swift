import Foundation

/// Sami Bot cihaz onayı — ortak veri modeli ve KANONİK serileştirme.
///
/// Bot (FreqtradeBot `sami_lib/sami_onay.py`) imzayı şöyle doğrular:
///   belge = json.loads(dosya); imza = belge.pop("imza")
///   govde = json.dumps(belge, sort_keys=True, separators=(",",":"), ensure_ascii=False)
///   Ed25519(acik_anahtar).verify(imza, govde)
///
/// Yani imza, "imza" alanı çıkarılmış sözlüğün Python-kanonik gösterimi üzerinedir.
/// `kanonikGovde` tam olarak o baytları üretir (anahtarlar sıralı, boşluksuz, ints tam
/// sayı, ASCII dışı ham UTF-8). Farklı tek bir bayt bile imzayı bozar.
public struct SamiCihaz: Equatable, Identifiable, Sendable {
    public let id: String       // IOPlatformUUID
    public var isim: String
    public var bitis: Int       // unix saniye; 0 = süresiz

    public init(id: String, isim: String, bitis: Int) {
        self.id = id
        self.isim = isim
        self.bitis = bitis
    }

    public var suresiz: Bool { bitis == 0 }

    /// Süre dolmamış mı? (süresiz her zaman geçerli)
    public func gecerli(_ simdi: TimeInterval = Date().timeIntervalSince1970) -> Bool {
        bitis == 0 || Double(bitis) >= simdi
    }
}

public struct SamiOnayBelge: Equatable, Sendable {
    public var surum: Int
    public var cihazlar: [SamiCihaz]
    public var guncelleme: Int

    public init(surum: Int = 1, cihazlar: [SamiCihaz] = [], guncelleme: Int = 0) {
        self.surum = surum
        self.cihazlar = cihazlar
        self.guncelleme = guncelleme
    }
}

public enum SamiOnay {
    /// Botun okuduğu iCloud onay dosyası (ortak sözleşme — birebir).
    public static var icloudURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Mobile Documents/com~apple~CloudDocs/SamiBot/onay.json")
    }

    /// Bu Mac'in değişmez donanım kimliği (IOPlatformUUID) — botla aynı kaynak.
    public static func cihazKimligi() -> String {
        let r = Shell.run("/usr/sbin/ioreg", ["-rd1", "-c", "IOPlatformExpertDevice"], timeout: 10)
        for satir in r.out.split(separator: "\n") where satir.contains("IOPlatformUUID") {
            let parcalar = satir.components(separatedBy: "\"")
            if parcalar.count >= 2 { return parcalar[parcalar.count - 2] }
        }
        return ""
    }

    /// Python `json.dumps(..., ensure_ascii=False)` ile birebir dize kaçışı.
    /// Yalnız `"` `\` ve 0x20 altı kontrol karakterleri kaçırılır; gerisi ham UTF-8.
    static func jsonKacis(_ s: String) -> String {
        var r = "\""
        for scalar in s.unicodeScalars {
            switch scalar {
            case "\"": r += "\\\""
            case "\\": r += "\\\\"
            case "\u{08}": r += "\\b"
            case "\u{09}": r += "\\t"
            case "\u{0A}": r += "\\n"
            case "\u{0C}": r += "\\f"
            case "\u{0D}": r += "\\r"
            default:
                if scalar.value < 0x20 {
                    r += String(format: "\\u%04x", scalar.value)
                } else {
                    r.unicodeScalars.append(scalar)
                }
            }
        }
        r += "\""
        return r
    }

    /// İmzalanacak kanonik gövde (imza alanı yok). Botun yeniden ürettiği baytlarla aynı olmalı.
    public static func kanonikGovde(_ belge: SamiOnayBelge) -> Data {
        let cihazParcalari = belge.cihazlar.map { c in
            "{\"bitis\":\(c.bitis),\"id\":\(jsonKacis(c.id)),\"isim\":\(jsonKacis(c.isim))}"
        }
        let cihazlar = "[" + cihazParcalari.joined(separator: ",") + "]"
        let s = "{\"cihazlar\":\(cihazlar),\"guncelleme\":\(belge.guncelleme),\"surum\":\(belge.surum)}"
        return Data(s.utf8)
    }

    /// iCloud'a yazılacak nihai (okunabilir) JSON — imza eklenir. Bot sırayı önemsemez,
    /// aynı değerlere çözümlenmesi yeterli; yine de sıralı/okunur yazılır.
    public static func dosyaVerisi(_ belge: SamiOnayBelge, imzaB64: String) throws -> Data {
        let cihazlar: [[String: Any]] = belge.cihazlar.map {
            ["id": $0.id, "isim": $0.isim, "bitis": NSNumber(value: $0.bitis)]
        }
        let sozluk: [String: Any] = [
            "surum": NSNumber(value: belge.surum),
            "cihazlar": cihazlar,
            "guncelleme": NSNumber(value: belge.guncelleme),
            "imza": imzaB64,
        ]
        return try JSONSerialization.data(withJSONObject: sozluk,
                                          options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes])
    }

    /// iCloud dosyasını ayrıştır: (imzasız belge, imza base64). Bozuksa nil.
    public static func belgeyiAyristir(_ data: Data) -> (belge: SamiOnayBelge, imza: String?)? {
        guard let kok = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        let surum = (kok["surum"] as? NSNumber)?.intValue ?? 1
        let guncelleme = (kok["guncelleme"] as? NSNumber)?.intValue ?? 0
        let imza = kok["imza"] as? String
        let ham = kok["cihazlar"] as? [[String: Any]] ?? []
        let cihazlar: [SamiCihaz] = ham.compactMap { c in
            guard let id = c["id"] as? String else { return nil }
            let isim = c["isim"] as? String ?? ""
            let bitis = (c["bitis"] as? NSNumber)?.intValue ?? 0
            return SamiCihaz(id: id, isim: isim, bitis: bitis)
        }
        return (SamiOnayBelge(surum: surum, cihazlar: cihazlar, guncelleme: guncelleme), imza)
    }
}
