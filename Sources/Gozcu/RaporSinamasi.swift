import Foundation
import GozcuCore
import Network

/// `Gozcu --rapor-sinama`: raporlayıcıyı YEREL sahte sunucuya karşı uçtan uca sınar (gerçek sunucuya yazmaz).
/// Kuyruk + yeniden deneme (503) + 401'de silme + sınır + komutla tanı + eksik + çökme + maskeleme + ayar kapalı.
enum RaporSinamasi {
    nonisolated(unsafe) private static var gecen = 0
    nonisolated(unsafe) private static var kalan = 0

    private static func denetle(_ kosul: Bool, _ ne: String, _ ayrinti: @autoclosure () -> String = "") {
        if kosul { gecen += 1; print("  ✓ \(ne)") } else { kalan += 1; print("  ✗ \(ne) \(ayrinti())") }
    }

    static func run() -> Never {
        let gecici = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-rapor-sinama-\(getpid())", isDirectory: true)
        guard let sunucu = try? SahteSunucu(), let port = sunucu.baslat() else {
            print("✗ sahte sunucu açılamadı"); exit(1)
        }
        let adres = "http://127.0.0.1:\(port)"
        print("• rapor sınaması (sahte sunucu \(adres), geçici klasör)")
        let r = Raporlayici(klasor: gecici, adres: adres)
        r.sinamaIcinBaslat()
        let kurulum = r.kurulum()

        // 1) hata satırı → kuyruk; 503 → kalır; sonra 200 → gider
        sunucu.putYanitlari = [503]
        r.sinamaGunluk("payda", "proje yüklenemedi: müşteri +41 79 123 45 67 · deneme@example.com · 2026-12-09 10:42:01 · 07:38:32")
        denetle(r.sinamaKuyruk().count == 1, "hata satırı kuyruğa yazıldı")
        r.sinamaGonder()
        denetle(r.sinamaKuyruk().count == 1 && sunucu.alinan.count == 1, "503'te rapor kuyrukta kaldı (yeniden denenecek)")
        r.sinamaGonder()
        denetle(r.sinamaKuyruk().isEmpty && sunucu.alinan.count == 2, "ikinci denemede gönderildi, kuyruktan silindi")
        if let son = sunucu.alinan.last {
            let g = son.govde
            denetle(son.yontem == "PUT" && son.yol.hasPrefix("/raporlar/") && son.yol.hasSuffix(".json")
                    && RaporKurallari.kimlikGecerli(String(son.yol.dropFirst(10).dropLast(5))), "PUT /raporlar/{id}.json", son.yol)
            denetle(g["tur"] as? String == "hata" && g["platform"] as? String == "mac" && g["kurulum"] as? String == kurulum
                    && (g["zaman"] as? [String: String])?[".sv"] == "timestamp", "zorunlu alanlar (tür, platform, kurulum, sunucu saati)")
            let ozet = g["ozet"] as? String ?? ""
            denetle(ozet.contains("…67") && !ozet.contains("123 45") && ozet.contains("e-posta") && !ozet.contains("example.com")
                    && ozet.contains("2026-12-09 10:42:01") && ozet.contains("07:38:32"), "özette numara/e-posta maskeli, saat/tarih korunur", ozet)
            let iz = g["iz"] as? String ?? ""
            denetle(iz.contains("[payda]") && !iz.contains("123 45 67") && !iz.contains("example.com"), "iz kara kutudan, maskeli")
            let imza = g["imza"] as? String ?? ""
            denetle(imza.hasPrefix("proje yüklenemedi/") && !imza.contains(where: \.isNumber), "imza alan/ileti, rakamsız", imza)
            denetle(g["sayi"] as? Int == 1 && (g["surum"] as? String)?.contains("+") == true, "sayı ve sürüm")
        } else { denetle(false, "sunucu raporu almadı") }

        // 2) aynı imza 6 saat içinde yeniden gönderilmez
        r.sinamaGunluk("payda", "proje yüklenemedi: müşteri +41 79 999 45 11 · deneme@example.com · 2026-12-09 10:42:01 · 07:38:32")
        denetle(r.sinamaKuyruk().isEmpty, "aynı hata 6 saat içinde ikinci kez gönderilmez (sayılır)")

        // 3) 401 → kural reddi: silinir, yeniden denenmez
        sunucu.putYanitlari = [401]
        r.sinamaGunluk("yanitlar", "eski kitaplık okunamadı")
        r.sinamaGonder()
        denetle(r.sinamaKuyruk().isEmpty, "401'de rapor atıldı (yeniden denenmez)")
        let oncekiSayi = sunucu.alinan.count
        r.sinamaGonder()
        denetle(sunucu.alinan.count == oncekiSayi, "atılan rapor bir daha gönderilmedi")

        // 4) olağan satır hata sayılmaz
        r.sinamaGunluk("payda", "proje yüklendi: 3 hesap")
        denetle(r.sinamaKuyruk().isEmpty, "olağan günlük satırı rapor olmaz")

        // 5) komut: tanı iste → tanı gelir (istek = id); aynı id ikinci kez yanıtlanmaz
        let komutId = "c" + String(UUID().uuidString.lowercased().filter(\.isHexDigit).prefix(10))
        sunucu.komutlar[kurulum] = #"{"id":"\#(komutId)","istek":"tani","zaman":\#(Int64(Date().timeIntervalSince1970 * 1000))}"#
        r.sinamaKomutYokla()
        r.sinamaGonder()
        let tanilar = sunucu.alinan.filter { $0.govde["tur"] as? String == "tani" }
        denetle(tanilar.count == 1 && tanilar.first?.govde["istek"] as? String == komutId, "komutla tanı gönderildi (istek = komut id)")
        denetle(sunucu.getYollari.contains("/komutlar/\(kurulum).json") && sunucu.getYollari.contains("/komutlar/hepsi.json"),
                "kendi komut kaydı ve 'hepsi' okundu")
        r.sinamaKomutYokla()
        r.sinamaGonder()
        denetle(sunucu.alinan.filter { $0.govde["tur"] as? String == "tani" }.count == 1, "aynı komut ikinci kez yanıtlanmadı")
        sunucu.komutlar["hepsi"] = #"{"id":"ceski0001","istek":"tani","zaman":1000}"#
        r.sinamaKomutYokla()
        r.sinamaGonder()
        denetle(sunucu.alinan.filter { $0.govde["tur"] as? String == "tani" }.count == 1, "24 saatten eski komut yanıtlanmaz")

        // 6) eksik: sohbet açık, 30 sn numara da ad da yok
        let t0 = Date()
        for i in 0...21 {
            r.sinamaOkuma(PaydaOkumaOlayi(uygulama: "WhatsApp", hesap: "", numaraMaskeli: nil, adVar: false,
                                         sohbetAcik: true, belirsiz: false, ms: 40),
                          iz: "görünüm odak · şeritte 0 numara · ad yok", zaman: t0.addingTimeInterval(Double(i) * 1.5))
        }
        r.sinamaGonder()
        let eksik = sunucu.alinan.last { $0.govde["tur"] as? String == "eksik" }
        denetle(eksik?.govde["imza"] as? String == "payda-okuma/baslik-yok", "30 sn okunamayan başlık → eksik raporu")
        denetle((eksik?.govde["ek"] as? String)?.contains("okumaIzi") == true, "eksik raporunda okuma izi var")

        // 7) çökme: .ips özeti, ikinci taramada tekrar yok
        let cokmeKlasoru = gecici.appendingPathComponent("DiagnosticReports", isDirectory: true)
        try? FileManager.default.createDirectory(at: cokmeKlasoru, withIntermediateDirectories: true)
        try? ornekIps.write(to: cokmeKlasoru.appendingPathComponent("Gozcu-2026-12-09-104201.ips"), atomically: true, encoding: .utf8)
        r.sinamaCokmeTara(cokmeKlasoru)
        r.sinamaGonder()
        let cokme = sunucu.alinan.filter { $0.govde["tur"] as? String == "cokme" }
        denetle(cokme.count == 1 && (cokme.first?.govde["ozet"] as? String)?.contains("EXC_BREAKPOINT") == true, "çökme raporu (.ips özeti)")
        r.sinamaCokmeTara(cokmeKlasoru)
        r.sinamaGonder()
        denetle(sunucu.alinan.filter { $0.govde["tur"] as? String == "cokme" }.count == 1, "aynı çökme ikinci kez gönderilmez")

        // 8) ayar kapalı: hiçbir şey kuyruğa girmez, gönderilmez
        let kapali = Raporlayici(klasor: gecici.appendingPathComponent("kapali"), adres: adres, ayarAcik: { false })
        kapali.sinamaIcinBaslat()
        let once = sunucu.alinan.count
        kapali.sinamaGunluk("payda", "ses üretilemedi: zaman aşımı")
        kapali.sinamaGonder()
        denetle(kapali.sinamaKuyruk().isEmpty && sunucu.alinan.count == once, "ayar kapalıyken hiçbir şey gönderilmez")

        // 9) adres kuralları
        denetle(RaporKurallari.adres(ortam: ["GOZCU_RAPOR_ADRESI": "kapali"]) == nil
                && RaporKurallari.adres(ortam: ["GITHUB_ACTIONS": "true"]) == nil
                && RaporKurallari.adres(ortam: [:]) == RaporKurallari.varsayilanAdres, "kapatma kuralları (kapali, CI)")

        sunucu.durdur()
        try? FileManager.default.removeItem(at: gecici)   // exit() defer'ı çalıştırmaz
        print(kalan == 0 ? "RAPOR SINAMASI GEÇTİ (\(gecen) kontrol)" : "RAPOR SINAMASI KALDI: \(kalan) başarısız")
        exit(kalan == 0 ? 0 : 1)
    }

    static let ornekIps = """
    {"app_name":"Gozcu","app_version":"3.4.0","bug_type":"309","name":"Gozcu"}
    {"exception":{"type":"EXC_BREAKPOINT","signal":"SIGTRAP"},"faultingThread":0,"usedImages":[{"name":"Gozcu"},{"name":"libswiftCore.dylib"}],"threads":[{"frames":[{"imageIndex":1,"symbol":"_assertionFailure"},{"imageIndex":0,"symbol":"PaydaBridge.applyChatRead(_:)"},{"imageIndex":0,"imageOffset":4242}]}]}
    """
}

/// Yalnız 127.0.0.1'de dinleyen küçük HTTP sunucusu (Firebase Realtime Database'in sahtesi).
final class SahteSunucu: @unchecked Sendable {
    struct Istek { let yontem: String; let yol: String; let govde: [String: Any] }

    private let dinleyici: NWListener
    private let kuyruk = DispatchQueue(label: "gozcu.sahte-sunucu")
    private let kilit = NSLock()
    private var _alinan: [Istek] = []
    private var _getYollari: [String] = []
    private var _putYanitlari: [Int] = []
    private var _komutlar: [String: String] = [:]

    var alinan: [Istek] { kilit.withLock { _alinan } }
    var getYollari: [String] { kilit.withLock { _getYollari } }
    var putYanitlari: [Int] { get { kilit.withLock { _putYanitlari } } set { kilit.withLock { _putYanitlari = newValue } } }
    var komutlar: [String: String] { get { kilit.withLock { _komutlar } } set { kilit.withLock { _komutlar = newValue } } }

    init() throws {
        let p = NWParameters.tcp
        p.requiredLocalEndpoint = .hostPort(host: .ipv4(.loopback), port: .any)
        dinleyici = try NWListener(using: p)
    }

    func baslat() -> UInt16? {
        let hazir = DispatchSemaphore(value: 0)
        dinleyici.stateUpdateHandler = { durum in
            if case .ready = durum { hazir.signal() }
            if case .failed = durum { hazir.signal() }
        }
        dinleyici.newConnectionHandler = { [weak self] baglanti in
            guard let self else { return }
            baglanti.start(queue: self.kuyruk)
            self.oku(baglanti, Data())
        }
        dinleyici.start(queue: kuyruk)
        _ = hazir.wait(timeout: .now() + 5)
        return dinleyici.port?.rawValue
    }

    func durdur() { dinleyici.cancel() }

    private func oku(_ baglanti: NWConnection, _ birikmis: Data) {
        baglanti.receive(minimumIncompleteLength: 1, maximumLength: 1 << 20) { [weak self] veri, _, bitti, hata in
            guard let self else { return }
            var tampon = birikmis
            if let veri { tampon.append(veri) }
            if let istek = Self.ayristir(tampon) { self.yanitla(baglanti, istek) }
            else if bitti || hata != nil { baglanti.cancel() }
            else { self.oku(baglanti, tampon) }
        }
    }

    private static func ayristir(_ tampon: Data) -> (yontem: String, yol: String, govde: Data)? {
        guard let ayrac = tampon.range(of: Data("\r\n\r\n".utf8)),
              let bas = String(data: tampon[..<ayrac.lowerBound], encoding: .utf8) else { return nil }
        let satirlar = bas.components(separatedBy: "\r\n")
        let ilk = satirlar.first?.split(separator: " ") ?? []
        guard ilk.count >= 2 else { return nil }
        let uzunluk = satirlar.dropFirst().compactMap { satir -> Int? in
            let p = satir.split(separator: ":", maxSplits: 1)
            return p.count == 2 && p[0].lowercased() == "content-length" ? Int(p[1].trimmingCharacters(in: .whitespaces)) : nil
        }.first ?? 0
        let govde = tampon[ayrac.upperBound...]
        guard govde.count >= uzunluk else { return nil }
        return (String(ilk[0]), String(ilk[1]), Data(govde.prefix(uzunluk)))
    }

    private func yanitla(_ baglanti: NWConnection, _ istek: (yontem: String, yol: String, govde: Data)) {
        var kod = 200
        var cevap = "null"
        kilit.withLock {
            if istek.yontem == "PUT" {
                kod = _putYanitlari.isEmpty ? 200 : _putYanitlari.removeFirst()
                let govde = (try? JSONSerialization.jsonObject(with: istek.govde)) as? [String: Any] ?? [:]
                _alinan.append(Istek(yontem: istek.yontem, yol: istek.yol, govde: govde))
                cevap = kod == 200 ? String(data: istek.govde, encoding: .utf8) ?? "null" : #"{"error":"Permission denied"}"#
            } else {
                _getYollari.append(istek.yol)
                let hedef = istek.yol.replacingOccurrences(of: "/komutlar/", with: "").replacingOccurrences(of: ".json", with: "")
                cevap = _komutlar[hedef] ?? "null"
            }
        }
        let metin = "HTTP/1.1 \(kod) X\r\nContent-Type: application/json\r\nContent-Length: \(cevap.utf8.count)\r\nConnection: close\r\n\r\n\(cevap)"
        baglanti.send(content: Data(metin.utf8), completion: .contentProcessed { _ in baglanti.cancel() })
    }
}
