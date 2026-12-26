import Foundation

/// Gözcü raporları (raporlar/PROTOKOL.md): ağsız, test edilebilir kurallar.
/// Raporlayıcı (Gozcu hedefi) yalnız bunları uygular; kişisel veri maskelemesi burada.
public enum RaporTuru: String, Codable, Sendable, CaseIterable {
    case cokme, hata, eksik, nabiz, tani
}

public enum RaporKurallari {
    public static let varsayilanAdres = "https://gozcu-raporlar-default-rtdb.europe-west1.firebasedatabase.app"

    // MARK: - Alan sınırları

    public static let izSiniri = 90_000
    public static let ekSiniri = 25_000
    public static let ozetSiniri = 500
    public static let imzaSiniri = 200
    public static let surumSiniri = 64
    public static let cihazSiniri = 64
    public static let osSiniri = 120
    public static let kimlikSiniri = 40
    public static let kuyrukSiniri = 50

    // MARK: - Gizlilik

    // Windows (windows/Gozcu.Core/Raporlar.cs) ile aynı kurallar:
    // günlük saatleri ve tarihleri numara sanılmasın: önce saklanır, maskelemeden sonra geri konur.
    private static let tarih = try! NSRegularExpression(
        pattern: #"\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2}(?::\d{2})?(?:\.\d+)?)?|\b\d{1,2}:\d{2}(?::\d{2})?\b"#)
    // Rakam grupları arasında en çok İKİ ayraç (boşluk, -, (, ), .): "+41 79 845 79 55", "(0532) 123-45-67".
    private static let rakamlar = try! NSRegularExpression(pattern: #"\+?\(?\d(?:[ \-().]{0,2}\d)+"#)
    private static let eposta = try! NSRegularExpression(pattern: #"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}"#)
    private static let sakli = try! NSRegularExpression(pattern: "\u{1}(\\d+)\u{2}")

    /// Eşleşmeleri sondan başa değiştirir (NSRegularExpression'da kapanışlı değiştirme yok).
    private static func degistir(_ desen: NSRegularExpression, _ metin: String, _ blok: (NSTextCheckingResult, NSString) -> String) -> String {
        let ns = metin as NSString
        var sonuc = metin as NSString
        for e in desen.matches(in: metin, range: NSRange(location: 0, length: ns.length)).reversed() {
            sonuc = sonuc.replacingCharacters(in: e.range, with: blok(e, ns)) as NSString
        }
        return sonuc as String
    }

    /// 6 ve daha çok rakamlı dizi → "…" + son 2 rakam; e-posta → "e-posta". Saat/tarih korunur.
    public static func maskele(_ metin: String) -> String {
        guard !metin.isEmpty else { return "" }
        var saklanan: [String] = []
        let ara0 = degistir(tarih, metin) { e, ns in
            saklanan.append(ns.substring(with: e.range))
            return "\u{1}\(saklanan.count - 1)\u{2}"
        }
        let ara1 = eposta.stringByReplacingMatches(in: ara0, range: NSRange(location: 0, length: (ara0 as NSString).length),
                                                   withTemplate: "e-posta")
        let ara2 = degistir(rakamlar, ara1) { e, ns in
            let parca = ns.substring(with: e.range)
            let rakam = parca.filter(\.isASCIIDigit)
            return rakam.count >= 6 ? "…" + String(rakam.suffix(2)) : parca
        }
        return degistir(sakli, ara2) { e, ns in
            let no = Int(ns.substring(with: e.range(at: 1))) ?? 0
            return no < saklanan.count ? saklanan[no] : ""
        }
    }

    // MARK: - İmza ve kimlik

    private static let yol = try! NSRegularExpression(pattern: #"[A-Za-z]:\\[^\s:]+|/(?:Users|home|private|tmp)/[^\s:]+"#)
    private static let bosluk = try! NSRegularExpression(pattern: #"\s+"#)
    private static let sayilar = try! NSRegularExpression(pattern: #"\d+"#)

    /// Gruplama anahtarı: "alan/ileti", rakamlar '#', yollar kısaltılmış, en çok 200 karakter (Windows ile aynı).
    public static func imza(alan: String, ileti: String) -> String {
        func tumu(_ d: NSRegularExpression, _ m: String, _ y: String) -> String {
            d.stringByReplacingMatches(in: m, range: NSRange(location: 0, length: (m as NSString).length), withTemplate: y)
        }
        var temiz = tumu(yol, maskele(ileti), "<yol>")
        temiz = tumu(sayilar, temiz, "#")
        temiz = tumu(bosluk, temiz, " ").trimmingCharacters(in: .whitespaces)
        return kirp("\(alan.trimmingCharacters(in: .whitespaces))/\(temiz)", imzaSiniri)
    }

    /// Günlük satırından alan ve ileti: "erişim: indirme hatası: …" → ("erişim", "indirme hatası: …").
    public static func ayir(_ satir: String) -> (alan: String, ileti: String) {
        if let i = satir.firstIndex(of: ":") {
            let uzunluk = satir.distance(from: satir.startIndex, to: i)
            if uzunluk > 0, uzunluk <= 40 {
                return (String(satir[..<i]).trimmingCharacters(in: .whitespaces),
                        String(satir[satir.index(after: i)...]).trimmingCharacters(in: .whitespaces))
            }
        }
        let ilk = satir.split(separator: " ", omittingEmptySubsequences: true).first.map(String.init) ?? "genel"
        return (ilk, satir.trimmingCharacters(in: .whitespaces))
    }

    /// Rapor kimliği: "{kurulumun ilk 8'i}-{unix ms}-{rastgele 4}", yalnız [A-Za-z0-9-], en çok 40.
    public static func kimlik(kurulum: String, ms: Int64, rastgele: String) -> String {
        func temiz(_ s: String) -> String { String(s.filter { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-") }) }
        let bas = String(temiz(kurulum).prefix(8))
        return String("\(bas.isEmpty ? "x" : bas)-\(ms)-\(String(temiz(rastgele).prefix(4)))".prefix(kimlikSiniri))
    }

    public static func kimlikGecerli(_ id: String) -> Bool {
        !id.isEmpty && id.count <= kimlikSiniri && id.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-") }
    }

    // MARK: - Kırpma

    public static func kirp(_ s: String, _ sinir: Int) -> String { s.count <= sinir ? s : String(s.prefix(sinir)) }

    /// İz sondan kırpılır (en yeni olaylar kalır), başına "…".
    public static func izKirp(_ s: String) -> String { s.count <= izSiniri ? s : "…" + String(s.suffix(izSiniri - 1)) }

    /// Özet tek satır.
    public static func ozetKirp(_ s: String) -> String {
        kirp(s.replacingOccurrences(of: "\r", with: " ").replacingOccurrences(of: "\n", with: " ")
            .trimmingCharacters(in: .whitespaces), ozetSiniri)
    }

    // MARK: - Kuyruk

    public enum KuyrukKarari: Equatable, Sendable {
        case gonderildi, reddedildi, kalsin
        public var silinsin: Bool { self != .kalsin }
    }

    /// 2xx → gönderildi · 400/401/403 → kural reddi ya da zaten var (atılır) · ağ hatası (nil) / 5xx / diğer → kalsın.
    public static func kuyrukKarari(durum: Int?) -> KuyrukKarari {
        guard let durum else { return .kalsin }
        if (200..<300).contains(durum) { return .gonderildi }
        if [400, 401, 403].contains(durum) { return .reddedildi }
        return .kalsin
    }

    /// Kuyrukta 50'den fazla dosya varsa silinecek en eskiler (ad: "{ms}-…" → ada göre sıralı).
    public static func fazlalar(_ dosyalar: [String], sinir: Int = kuyrukSiniri) -> [String] {
        let sirali = dosyalar.sorted()
        return sirali.count > sinir ? Array(sirali.prefix(sirali.count - sinir)) : []
    }

    // MARK: - Ayar

    /// Ortama göre adres: nil → raporlayıcı kapalı.
    /// GOZCU_RAPOR_ADRESI=kapali → kapalı; başka değer → o adres; GITHUB_ACTIONS=true ve adres yoksa kapalı.
    public static func adres(ortam: [String: String], varsayilan: String = varsayilanAdres) -> String? {
        if let deger = ortam["GOZCU_RAPOR_ADRESI"]?.trimmingCharacters(in: .whitespaces), !deger.isEmpty {
            if deger.lowercased() == "kapali" || deger.lowercased() == "kapalı" { return nil }
            return deger.hasSuffix("/") ? String(deger.dropLast()) : deger
        }
        if ortam["GITHUB_ACTIONS"]?.lowercased() == "true" { return nil }
        return varsayilan
    }

    // MARK: - Hata satırı

    // Windows ile aynı: olumsuz fiil (okunamadı, yüklenemedi, kullanılamıyor…) + hata sözcükleri; olağan satırlar hariç.
    // Mac'e özgü: "izni yok" (erişilebilirlik/bildirim izni) da aksaklıktır.
    private static let olumsuz = try! NSRegularExpression(pattern: #"\w+(?:amadı|emedi|amıyor|emiyor|amaz|emez)\b"#,
                                                          options: [.caseInsensitive])
    private static let hataSozcukleri = ["hata", "başarısız", "yetmedi", "beklenmeyen", "exception", "çöktü", "zaman aşımı", "izni yok"]
    private static let olagan = ["hata yok", "hatasız", "hata raporu", "rapor:"]

    /// Günlük satırı bir hata/aksaklık mı?
    public static func hataMi(_ satir: String) -> Bool {
        let kucuk = satir.lowercased(with: Locale(identifier: "tr_TR"))
        guard !kucuk.trimmingCharacters(in: .whitespaces).isEmpty, !olagan.contains(where: { kucuk.contains($0) }) else { return false }
        return hataSozcukleri.contains { kucuk.contains($0) }
            || olumsuz.firstMatch(in: kucuk, range: NSRange(location: 0, length: (kucuk as NSString).length)) != nil
    }
}

// MARK: - Sınırlar (kuruluma göre, diske yazılır)

/// hata: aynı imza 6 saatte 1 · eksik: aynı imza 1 saatte 1 · çökme: günde 10 · toplam: günde 60.
/// Arada görülenler sayılır; gönderilen raporun `sayi` alanı (bu dahil) olur.
public struct RaporSiniri: Codable, Equatable, Sendable {
    public static let hataAraligi: TimeInterval = 6 * 3600
    public static let eksikAraligi: TimeInterval = 3600
    public static let gunlukCokme = 10
    public static let gunlukToplam = 60

    public var sonGonderim: [String: Double] = [:]
    public var bekleyen: [String: Int] = [:]
    public var gun: String = ""
    public var gunlukSayi: [String: Int] = [:]
    /// Son nabızdan beri imza başına görülme (nabızda gönderilip sıfırlanır).
    public var sayaclar: [String: Int] = [:]

    public init() {}

    static func gunAnahtari(_ tarih: Date, takvim: Calendar) -> String {
        let p = takvim.dateComponents([.year, .month, .day], from: tarih)
        return String(format: "%04d-%02d-%02d", p.year ?? 0, p.month ?? 0, p.day ?? 0)
    }

    /// Bu olay şimdi gönderilsin mi? Gönderilecekse `sayi` (bu olay dahil, arada bastırılanlarla) döner.
    public mutating func karar(_ tur: RaporTuru, imza: String, simdi: Date, takvim: Calendar = .current) -> (gonder: Bool, sayi: Int) {
        let bugun = Self.gunAnahtari(simdi, takvim: takvim)
        if bugun != gun { gun = bugun; gunlukSayi = [:] }
        let anahtar = "\(tur.rawValue)|\(imza)"
        if tur == .hata || tur == .eksik || tur == .cokme { sayaclar[anahtar, default: 0] += 1 }
        // eski kayıtları ayıkla (dosya büyümesin)
        if sonGonderim.count > 500 {
            sonGonderim = sonGonderim.filter { simdi.timeIntervalSince1970 - $0.value < Self.hataAraligi }
        }
        let bastir: Bool
        switch tur {
        case .hata:
            bastir = sonGonderim[anahtar].map { simdi.timeIntervalSince1970 - $0 < Self.hataAraligi } ?? false
        case .eksik:
            bastir = sonGonderim[anahtar].map { simdi.timeIntervalSince1970 - $0 < Self.eksikAraligi } ?? false
        case .cokme:
            bastir = gunlukSayi["cokme", default: 0] >= Self.gunlukCokme
        case .nabiz, .tani:
            bastir = false
        }
        if bastir || gunlukSayi["toplam", default: 0] >= Self.gunlukToplam {
            bekleyen[anahtar, default: 0] += 1
            return (false, 0)
        }
        let sayi = bekleyen.removeValue(forKey: anahtar).map { $0 + 1 } ?? 1
        sonGonderim[anahtar] = simdi.timeIntervalSince1970
        gunlukSayi["toplam", default: 0] += 1
        if tur == .cokme { gunlukSayi["cokme", default: 0] += 1 }
        return (true, sayi)
    }

    /// Nabız için: sayaçları al ve sıfırla.
    public mutating func sayaclariAl() -> [String: Int] {
        defer { sayaclar = [:] }
        return sayaclar
    }
}

// MARK: - Payda okuma izleyici (eksik tespiti)

/// Bir başlık okumasının sonucu (numara maskeli; ad yalnız var/yok).
public struct PaydaOkumaOlayi: Equatable, Sendable {
    public var uygulama: String
    public var hesap: String
    public var numaraMaskeli: String?
    public var adVar: Bool
    /// Sohbet açık (yazı kutusu sağ bölmede ve odakta) → başlık okunabilmeliydi.
    public var sohbetAcik: Bool
    /// Ferdium: açık hesap belirlenemedi (şeritte birden çok farklı numara).
    public var belirsiz: Bool
    public var ms: Int

    public init(uygulama: String, hesap: String, numaraMaskeli: String?, adVar: Bool, sohbetAcik: Bool, belirsiz: Bool, ms: Int) {
        self.uygulama = uygulama; self.hesap = hesap; self.numaraMaskeli = numaraMaskeli
        self.adVar = adVar; self.sohbetAcik = sohbetAcik; self.belirsiz = belirsiz; self.ms = ms
    }

    public var okundu: Bool { numaraMaskeli != nil || adVar }
    public var yer: String { hesap.isEmpty ? uygulama : "\(uygulama)·\(hesap)" }
}

public struct PaydaOkumaIzleyici: Sendable {
    public static let baslikYokSuresi: TimeInterval = 30
    public static let belirsizSuresi: TimeInterval = 10
    /// Okumalar arasında bu kadar boşluk olursa süreklilik bozulur (uygulama arkaya gitti vb.).
    public static let kopukluk: TimeInterval = 6

    public struct Sonuc: Equatable, Sendable {
        public var durumSatiri: String?
        public var eksik: (imza: String, ozet: String)?
        public static func == (a: Sonuc, b: Sonuc) -> Bool {
            a.durumSatiri == b.durumSatiri && a.eksik?.imza == b.eksik?.imza && a.eksik?.ozet == b.eksik?.ozet
        }
    }

    private var sonOlay: Date?
    private var sonDurum: String?
    private var okunamayanBasi: Date?
    private var belirsizBasi: Date?
    private var bildirildi: Set<String> = []
    public private(set) var okunan = 0
    public private(set) var okunamayan = 0
    public private(set) var toplamMs = 0

    public init() {}

    public mutating func isle(_ olay: PaydaOkumaOlayi, simdi: Date) -> Sonuc {
        if let son = sonOlay, simdi.timeIntervalSince(son) > Self.kopukluk {
            okunamayanBasi = nil; belirsizBasi = nil
        }
        sonOlay = simdi
        if olay.okundu { okunan += 1 } else { okunamayan += 1 }
        toplamMs += olay.ms

        var sonuc = Sonuc()
        let durum: String
        if let numara = olay.numaraMaskeli { durum = "numara \(numara)" }
        else if olay.adVar { durum = "ad var (numara yok)" }
        else if olay.belirsiz { durum = "açık hesap belirsiz" }
        else { durum = olay.sohbetAcik ? "okunamadı (sohbet açık)" : "okunamadı" }
        let anahtar = "\(olay.yer)|\(durum)"
        if anahtar != sonDurum {
            sonDurum = anahtar
            sonuc.durumSatiri = "payda okuma: \(olay.yer) \(durum) (\(olay.ms) ms)"
        }

        if olay.okundu {
            okunamayanBasi = nil; belirsizBasi = nil; bildirildi = []
            return sonuc
        }
        if olay.belirsiz {
            belirsizBasi = belirsizBasi ?? simdi
            if let bas = belirsizBasi, simdi.timeIntervalSince(bas) >= Self.belirsizSuresi, bildirildi.insert("belirsiz").inserted {
                sonuc.eksik = ("payda-okuma/hesap-belirsiz",
                               "\(olay.yer): açık hesap \(Int(simdi.timeIntervalSince(bas))) sn belirlenemedi (başlıkta birden çok numara)")
            }
        } else { belirsizBasi = nil }
        if olay.sohbetAcik && !olay.belirsiz {
            okunamayanBasi = okunamayanBasi ?? simdi
            if sonuc.eksik == nil, let bas = okunamayanBasi, simdi.timeIntervalSince(bas) >= Self.baslikYokSuresi,
               bildirildi.insert("baslik").inserted {
                sonuc.eksik = ("payda-okuma/baslik-yok",
                               "\(olay.yer): sohbet açıkken \(Int(simdi.timeIntervalSince(bas))) sn numara da ad da okunamadı")
            }
        } else if !olay.sohbetAcik { okunamayanBasi = nil }
        return sonuc
    }

    /// Nabız için okuma istatistiği (sonra sıfırlanır).
    public mutating func istatistikAl() -> [String: Int] {
        defer { okunan = 0; okunamayan = 0; toplamMs = 0 }
        let toplam = okunan + okunamayan
        return ["okunan": okunan, "okunamayan": okunamayan, "ortalamaMs": toplam == 0 ? 0 : toplamMs / toplam]
    }
}

// MARK: - Çökme raporu (.ips) özeti

public enum CokmeOzeti {
    public struct Ozet: Equatable, Sendable {
        public var ozet: String
        public var imza: String
        public var ayrinti: String
    }

    /// macOS .ips dosyası: ilk satır JSON başlık, kalanı JSON gövde. İstisna türü + çöken iş parçacığının ilk 15 çerçevesi.
    /// Kurulu uygulamanın değil, geliştirme sırasında terminalden çalıştırılan kopyanın (paketsiz) çökmesi raporlanmaz.
    public static func ozetle(_ ips: String) -> Ozet? {
        guard let satirSonu = ips.firstIndex(of: "\n") else { return nil }
        let basMetni = String(ips[..<satirSonu])
        let govdeMetni = String(ips[ips.index(after: satirSonu)...])
        let bas = (try? JSONSerialization.jsonObject(with: Data(basMetni.utf8))) as? [String: Any] ?? [:]
        guard let govde = (try? JSONSerialization.jsonObject(with: Data(govdeMetni.utf8))) as? [String: Any] else { return nil }
        if let yol = govde["procPath"] as? String, !yol.contains(".app/Contents/") { return nil }
        let istisna = govde["exception"] as? [String: Any] ?? [:]
        let tur = istisna["type"] as? String ?? "?"
        let sinyal = istisna["signal"] as? String ?? ""
        let gorunturler = (govde["usedImages"] as? [[String: Any]] ?? []).map { $0["name"] as? String ?? "?" }
        let cokenNo = govde["faultingThread"] as? Int ?? 0
        let iplikler = govde["threads"] as? [[String: Any]] ?? []
        var cerceveler: [String] = []
        if cokenNo < iplikler.count {
            for c in (iplikler[cokenNo]["frames"] as? [[String: Any]] ?? []).prefix(15) {
                let gorunti = (c["imageIndex"] as? Int).flatMap { $0 < gorunturler.count ? gorunturler[$0] : nil } ?? "?"
                let sembol = c["symbol"] as? String ?? "+\(c["imageOffset"] as? Int ?? 0)"
                cerceveler.append("\(gorunti) \(sembol)")
            }
        }
        let neden = (govde["crashInfo"] as? [String: Any]).flatMap { $0["message"] as? String }
            ?? (govde["asi"] as? [String: Any]).map { "\($0)" }
        let surum = bas["app_version"] as? String ?? (govde["procVersion"] as? String) ?? "?"
        let ilkGozcu = cerceveler.first { $0.hasPrefix("Gozcu ") } ?? cerceveler.first ?? "?"
        let ozet = RaporKurallari.ozetKirp("çökme: \(tur) \(sinyal) · \(ilkGozcu)".replacingOccurrences(of: "  ", with: " "))
        var ayrinti = "sürüm \(surum) · \(tur) \(sinyal) · çöken iş parçacığı \(cokenNo)\n"
        if let neden { ayrinti += "neden: \(RaporKurallari.maskele(neden))\n" }
        ayrinti += cerceveler.enumerated().map { "\($0.offset) \($0.element)" }.joined(separator: "\n")
        return Ozet(ozet: ozet, imza: RaporKurallari.imza(alan: "cokme", ileti: "\(tur) \(ilkGozcu)"), ayrinti: ayrinti)
    }
}

private extension Character {
    var isASCIIDigit: Bool { ("0"..."9").contains(self) }
}
