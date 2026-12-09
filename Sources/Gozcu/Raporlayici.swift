import AppKit
import GozcuCore

/// Gözcü raporları (raporlar/PROTOKOL.md): sorun olunca teknik tanı bilgisini arka planda gönderir.
/// Kullanıcıya pencere/bildirim gösterilmez. Numara/e-posta maskelenir; mesaj, ses metni, kişi adı hiç gönderilmez.
/// Tüm iş iki seri kuyrukta: `durum` (hızlı, bellek + disk durumu) ve `ag` (engelleyici HTTP).
final class Raporlayici: @unchecked Sendable {
    static let shared = Raporlayici()
    /// Genel ayarlardaki "Hata raporlarını otomatik gönder" (varsayılan açık).
    static let ayarAnahtari = "hataRaporlariAcik"
    static let karaKutuSiniri = 400
    static let tikAraligi: TimeInterval = 120

    let klasor: URL
    let adres: String?
    private let kuyrukKlasoru: URL
    private let durumDosyasi: URL
    private let oturum: URLSession
    private let ayarAcik: @Sendable () -> Bool
    private let durum = DispatchQueue(label: "com.sami.gozcu.rapor.durum")
    private let ag = DispatchQueue(label: "com.sami.gozcu.rapor.ag")

    /// Kuruluma göre kalıcı durum (sınırlar, son nabız, işlenen komutlar, gönderilen çökmeler).
    struct Kalici: Codable {
        var siniri = RaporSiniri()
        var sonNabiz: Double = 0
        var sonNabizSurum = ""
        var sonKomut: [String: String] = [:]
        var cokmeler: [String] = []
        var cokmeTarandi = false
    }

    // `durum` kuyruğunda:
    private var kalici = Kalici()
    private var karaKutu: [String] = []
    private var izleyici = PaydaOkumaIzleyici()
    private var sonOkumaIzi = ""
    private var calisiyor = false
    private var baslangic = Date()
    private var zamanlayici: DispatchSourceTimer?
    private var araclar: [String: String] = [:]
    private var ilkTik = true
    private var kurulumKimligi: String?
    /// Sınamada kapalı: gönderim yalnız açıkça istenince olur (yarış olmasın).
    private var otomatikGonder = true
    /// Araç/ayar özeti (yalnız ana iş parçacığında çağrılır). AppDelegate kurar.
    private var durumSaglayici: (@MainActor @Sendable () -> [String: String])?

    init(klasor: URL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Gozcu", isDirectory: true),
         adres: String? = RaporKurallari.adres(ortam: ProcessInfo.processInfo.environment),
         oturum: URLSession? = nil,
         ayarAcik: @escaping @Sendable () -> Bool = { UserDefaults.standard.object(forKey: Raporlayici.ayarAnahtari) as? Bool ?? true }) {
        self.klasor = klasor
        self.adres = adres
        self.kuyrukKlasoru = klasor.appendingPathComponent("raporlar", isDirectory: true)
        self.durumDosyasi = klasor.appendingPathComponent("rapor-durum.json")
        let ayar = URLSessionConfiguration.ephemeral
        ayar.timeoutIntervalForRequest = 15
        ayar.timeoutIntervalForResource = 30
        ayar.waitsForConnectivity = false
        self.oturum = oturum ?? URLSession(configuration: ayar)
        self.ayarAcik = ayarAcik
    }

    // MARK: - Kimlik

    static var surum: String {
        let kisa = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"
        let kaynak = Bundle.main.object(forInfoDictionaryKey: "GozcuKaynakSurumu") as? String ?? "yok"
        return RaporKurallari.kirp("\(kisa)+\(kaynak)", RaporKurallari.surumSiniri)
    }

    static var isletimSistemi: String {
        let v = ProcessInfo.processInfo.operatingSystemVersion
        return "macOS \(v.majorVersion).\(v.minorVersion).\(v.patchVersion)"
    }

    /// Bilgisayar adı (bir kez sorulur; Host yavaş olabilir).
    static let cihazAdi: String = RaporKurallari.kirp(Host.current().localizedName ?? ProcessInfo.processInfo.hostName,
                                                      RaporKurallari.cihazSiniri)

    /// Kuruluma özgü rastgele kimlik (ilk açılışta üretilir, diskte tutulur).
    func kurulum() -> String {
        if let kurulumKimligi { return kurulumKimligi }
        let dosya = klasor.appendingPathComponent("kurulum.txt")
        if let var_ = try? String(contentsOf: dosya, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines),
           !var_.isEmpty, var_.count <= RaporKurallari.kimlikSiniri {
            kurulumKimligi = var_
            return var_
        }
        let yeni = UUID().uuidString.lowercased()
        try? FileManager.default.createDirectory(at: klasor, withIntermediateDirectories: true)
        try? yeni.write(to: dosya, atomically: true, encoding: .utf8)
        kurulumKimligi = yeni
        return yeni
    }

    // MARK: - Başlatma

    /// Yalnız normal uygulama açılışında çağrılır (sınama kipleri `Never` ile önce çıkar).
    /// Paketlenmemiş (swift run) kopya, adres açıkça verilmedikçe rapor göndermez.
    func baslat(durumSaglayici: (@MainActor @Sendable () -> [String: String])?) {
        let paketli = Bundle.main.bundleURL.pathExtension == "app"
        let acikAdres = ProcessInfo.processInfo.environment["GOZCU_RAPOR_ADRESI"] != nil
        guard adres != nil, paketli || acikAdres, !CommandLine.arguments.contains("--kendini-cek") else { return }
        durum.async { [self] in
            guard !calisiyor else { return }
            self.durumSaglayici = durumSaglayici
            kaliciYukle()
            _ = kurulum()
            calisiyor = true
            baslangic = Date()
            let zaman = DispatchSource.makeTimerSource(queue: durum)
            zaman.schedule(deadline: .now() + 30, repeating: Self.tikAraligi, leeway: .seconds(10))
            zaman.setEventHandler { [weak self] in self?.tik() }
            zaman.resume()
            zamanlayici = zaman
        }
    }

    // MARK: - Girdiler (her iş parçacığından)

    /// Dağınık günlüklerin her satırı buraya da düşer: kara kutu + (hata belirten satırsa) `hata` raporu.
    func gunluk(_ kaynak: String, _ satir: String) {
        let zaman = Date()
        durum.async { [self] in
            karaKutuEkle(satir, kaynak: kaynak, zaman: zaman)
            if RaporKurallari.hataMi(satir) {
                let temiz = RaporKurallari.maskele(satir).trimmingCharacters(in: .whitespaces)
                let (alan, ileti) = RaporKurallari.ayir(temiz)
                rapor(.hata, imza: RaporKurallari.imza(alan: alan, ileti: ileti), ozet: "\(kaynak): \(temiz)")
            }
        }
    }

    /// Payda başlık okumasının sonucu (okuma kuyruğundan sonra ana iş parçacığında çağrılır).
    func paydaOkuma(_ olay: PaydaOkumaOlayi, iz: String) {
        let zaman = Date()
        durum.async { [self] in
            let sonuc = izleyici.isle(olay, simdi: zaman)
            sonOkumaIzi = RaporKurallari.maskele(iz)
            if let satir = sonuc.durumSatiri { karaKutuEkle(satir, kaynak: "okuma", zaman: zaman) }
            if let eksik = sonuc.eksik {
                karaKutuEkle("EKSİK: \(eksik.ozet)", kaynak: "okuma", zaman: zaman)
                rapor(.eksik, imza: eksik.imza, ozet: eksik.ozet,
                      ek: ["okumaIzi": sonOkumaIzi, "uygulama": olay.uygulama, "hesap": olay.hesap, "ms": olay.ms])
            }
        }
    }

    private func karaKutuEkle(_ satir: String, kaynak: String, zaman: Date) {
        let saat = Self.saatBicimi.string(from: zaman)
        karaKutu.append("\(saat) [\(kaynak)] \(RaporKurallari.maskele(satir))")
        if karaKutu.count > Self.karaKutuSiniri { karaKutu.removeFirst(karaKutu.count - Self.karaKutuSiniri) }
    }

    private static let saatBicimi: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "tr_TR")
        f.dateFormat = "HH:mm:ss"
        return f
    }()

    // MARK: - Rapor kuyruğa

    /// `durum` kuyruğunda çağrılır. Sınır izin verirse rapor diske yazılır ve gönderim tetiklenir.
    private func rapor(_ tur: RaporTuru, imza: String, ozet: String, ek: [String: Any]? = nil, iz: String? = nil,
                       istek: String? = nil, olay: Date = Date()) {
        guard calisiyor, ayarAcik() else { return }
        let karar = kalici.siniri.karar(tur, imza: imza, simdi: Date())
        kaliciKaydet()
        guard karar.gonder else { return }
        let govde = yuk(tur, imza: imza, ozet: ozet, ek: ek, iz: iz ?? karaKutu.joined(separator: "\n"),
                        istek: istek, sayi: karar.sayi, olay: olay)
        kuyrugaYaz(govde)
        if otomatikGonder { ag.async { [weak self] in self?.gonder() } }
    }

    private func yuk(_ tur: RaporTuru, imza: String, ozet: String, ek: [String: Any]?, iz: String,
                     istek: String?, sayi: Int, olay: Date, surumEki: String = "") -> [String: Any] {
        var govde: [String: Any] = [
            "tur": tur.rawValue,
            "platform": "mac",
            "surum": RaporKurallari.kirp(Self.surum + surumEki, RaporKurallari.surumSiniri),
            "kurulum": kurulum(),
            "zaman": [".sv": "timestamp"],
            "ozet": RaporKurallari.ozetKirp(RaporKurallari.maskele(ozet)),
            "cihaz": Self.cihazAdi,
            "os": RaporKurallari.kirp(Self.isletimSistemi, RaporKurallari.osSiniri),
            "olay": ISO8601DateFormatter.string(from: olay, timeZone: .current, formatOptions: [.withInternetDateTime]),
            "imza": RaporKurallari.kirp(imza, RaporKurallari.imzaSiniri),
            "sayi": sayi,
        ]
        let izMetni = RaporKurallari.izKirp(RaporKurallari.maskele(iz))
        if !izMetni.isEmpty { govde["iz"] = izMetni }
        if let ek, let veri = try? JSONSerialization.data(withJSONObject: ek, options: [.sortedKeys]),
           let metin = String(data: veri, encoding: .utf8) {
            govde["ek"] = RaporKurallari.kirp(RaporKurallari.maskele(metin), RaporKurallari.ekSiniri)
        }
        if let istek, RaporKurallari.kimlikGecerli(istek) { govde["istek"] = istek }
        return govde
    }

    private func kuyrugaYaz(_ govde: [String: Any]) {
        let ms = Int64(Date().timeIntervalSince1970 * 1000)
        let id = RaporKurallari.kimlik(kurulum: kurulum(), ms: ms, rastgele: String(UUID().uuidString.prefix(4)))
        guard let veri = try? JSONSerialization.data(withJSONObject: govde, options: [.sortedKeys]) else { return }
        try? FileManager.default.createDirectory(at: kuyrukKlasoru, withIntermediateDirectories: true)
        // Ad: "{ms}~{id}.json" → ada göre sıralama = zaman sırası.
        try? veri.write(to: kuyrukKlasoru.appendingPathComponent("\(ms)~\(id).json"), options: .atomic)
        let dosyalar = (try? FileManager.default.contentsOfDirectory(atPath: kuyrukKlasoru.path)) ?? []
        for fazla in RaporKurallari.fazlalar(dosyalar.filter { $0.hasSuffix(".json") }) {
            try? FileManager.default.removeItem(at: kuyrukKlasoru.appendingPathComponent(fazla))
        }
    }

    // MARK: - Ağ (`ag` kuyruğunda, engelleyici)

    /// Kuyruktaki raporları sırayla gönderir. Ağ hatası/5xx'te durur (2 dakika sonra yeniden denenir).
    private func gonder() {
        guard let adres, ayarAcik() else { return }
        let dosyalar = ((try? FileManager.default.contentsOfDirectory(atPath: kuyrukKlasoru.path)) ?? [])
            .filter { $0.hasSuffix(".json") }.sorted()
        for ad in dosyalar {
            let yol = kuyrukKlasoru.appendingPathComponent(ad)
            guard let veri = try? Data(contentsOf: yol) else { continue }
            let id = String(ad.dropLast(5).split(separator: "~").last ?? "")
            guard RaporKurallari.kimlikGecerli(id) else { try? FileManager.default.removeItem(at: yol); continue }
            let (durumKodu, _) = istek("PUT", "\(adres)/raporlar/\(id).json", govde: veri)
            let karar = RaporKurallari.kuyrukKarari(durum: durumKodu)
            if karar.silinsin { try? FileManager.default.removeItem(at: yol) } else { break }
        }
    }

    /// Geliştiricinin komutu (`scripts/raporlar.py cek`): kendi kaydı ve "hepsi".
    private func komutYokla() {
        guard let adres, ayarAcik() else { return }
        let kimlik = durum.sync { kurulum() }
        for hedef in [kimlik, "hepsi"] {
            let (kod, veri) = istek("GET", "\(adres)/komutlar/\(hedef).json", govde: nil)
            guard kod == 200, let veri, let komut = (try? JSONSerialization.jsonObject(with: veri)) as? [String: Any],
                  let id = komut["id"] as? String, RaporKurallari.kimlikGecerli(id),
                  (komut["istek"] as? String) == "tani" else { continue }
            if let zaman = komut["zaman"] as? Double, Date().timeIntervalSince1970 - zaman / 1000 > 24 * 3600 { continue }
            durum.async { [self] in
                guard kalici.sonKomut[hedef] != id else { return }
                kalici.sonKomut[hedef] = id
                kaliciKaydet()
                tani(istek: id)
            }
        }
    }

    /// Engelleyici HTTP isteği: (durum kodu ya da ağ hatasında nil, gövde).
    private func istek(_ yontem: String, _ adres: String, govde: Data?) -> (Int?, Data?) {
        guard let url = URL(string: adres) else { return (nil, nil) }
        var r = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 15)
        r.httpMethod = yontem
        r.httpBody = govde
        if govde != nil { r.setValue("application/json", forHTTPHeaderField: "Content-Type") }
        r.setValue("Gozcu-Rapor", forHTTPHeaderField: "User-Agent")
        let kutu = Kutu()
        let bitti = DispatchSemaphore(value: 0)
        oturum.dataTask(with: r) { data, response, _ in
            kutu.kod = (response as? HTTPURLResponse)?.statusCode
            kutu.veri = data
            bitti.signal()
        }.resume()
        bitti.wait()
        return (kutu.kod, kutu.veri)
    }

    private final class Kutu: @unchecked Sendable {
        var kod: Int?
        var veri: Data?
    }

    // MARK: - Zamanlayıcı (`durum` kuyruğunda)

    private func tik() {
        guard calisiyor else { return }
        araclariTazele()
        let gecen = Date().timeIntervalSince1970 - kalici.sonNabiz
        if ilkTik {
            // Açılış: sürüm değiştiyse ya da son nabızdan 20 saat geçtiyse.
            ilkTik = false
            cokmeleriTara()
            if kalici.sonNabizSurum != Self.surum || gecen >= 20 * 3600 { nabiz() }
        } else if gecen >= 24 * 3600 {
            nabiz()
        }
        ag.async { [weak self] in
            self?.gonder()
            self?.komutYokla()
        }
    }

    /// `durum` kuyruğunda; ana iş parçacığı bu kuyruğu hiç beklemediği için eşzamanlı sormak güvenli.
    private func araclariTazele() {
        guard let saglayici = durumSaglayici else { return }
        araclar = DispatchQueue.main.sync { MainActor.assumeIsolated { saglayici() } }
    }

    private func nabiz() {
        let sayaclar = kalici.siniri.sayaclariAl()
        let okuma = izleyici.istatistikAl()
        let sorun = sayaclar.values.reduce(0, +)
        let dakika = Int(Date().timeIntervalSince(baslangic) / 60)
        kalici.sonNabiz = Date().timeIntervalSince1970
        kalici.sonNabizSurum = Self.surum
        kaliciKaydet()
        rapor(.nabiz, imza: "nabiz", ozet: "nabız: \(Self.surum) · \(dakika) dk açık · \(sorun) sorun",
              ek: ["calismaSuresiDk": dakika, "sayaclar": sayaclar, "payda": okuma, "araclar": araclar,
                   "kuyruk": kuyruktakiSayi()],
              iz: karaKutu.suffix(60).joined(separator: "\n"))
    }

    /// Tam döküm: günlük dosyalarının sonu + bu oturumun kara kutusu + okuma izi + araç/ayar özeti.
    private func tani(istek: String?) {
        araclariTazele()
        var okuma = izleyici
        let istatistik = okuma.istatistikAl()
        let iz = Self.gunlukKuyruklari(satir: 120) + "\n--- bu oturum (kara kutu) ---\n" + karaKutu.joined(separator: "\n")
        rapor(.tani, imza: "tani", ozet: "tanı: \(Self.surum) · \(Int(Date().timeIntervalSince(baslangic) / 60)) dk açık",
              ek: ["araclar": araclar, "payda": ["sonOkumaIzi": sonOkumaIzi, "istatistik": istatistik],
                   "kuyruk": kuyruktakiSayi(), "calismaSuresiDk": Int(Date().timeIntervalSince(baslangic) / 60)],
              iz: iz, istek: istek)
    }

    private func kuyruktakiSayi() -> Int {
        ((try? FileManager.default.contentsOfDirectory(atPath: kuyrukKlasoru.path)) ?? []).filter { $0.hasSuffix(".json") }.count
    }

    // MARK: - Çökmeler

    static let cokmeKlasoru = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/DiagnosticReports")

    /// Bir önceki oturumların çökme raporları (.ips): daha önce gönderilmemiş olanlar. İlk taramada yalnız son 3 gün.
    private func cokmeleriTara(klasor: URL = Raporlayici.cokmeKlasoru) {
        let fm = FileManager.default
        let adlar = ((try? fm.contentsOfDirectory(atPath: klasor.path)) ?? [])
            .filter { $0.hasPrefix("Gozcu") && $0.hasSuffix(".ips") }.sorted()
        let ilk = !kalici.cokmeTarandi
        kalici.cokmeTarandi = true
        for ad in adlar where !kalici.cokmeler.contains(ad) {
            kalici.cokmeler.append(ad)
            let yol = klasor.appendingPathComponent(ad)
            if ilk, let tarih = (try? fm.attributesOfItem(atPath: yol.path))?[.modificationDate] as? Date,
               Date().timeIntervalSince(tarih) > 3 * 86400 { continue }
            guard let metin = try? String(contentsOf: yol, encoding: .utf8), let ozet = CokmeOzeti.ozetle(metin) else { continue }
            let tarih = (try? fm.attributesOfItem(atPath: yol.path))?[.modificationDate] as? Date ?? Date()
            rapor(.cokme, imza: ozet.imza, ozet: ozet.ozet, ek: ["ayrinti": ozet.ayrinti, "dosya": ad],
                  iz: Self.gunlukKuyruklari(satir: 80), olay: tarih)
        }
        if kalici.cokmeler.count > 200 { kalici.cokmeler.removeFirst(kalici.cokmeler.count - 200) }
        kaliciKaydet()
    }

    // MARK: - Günlük dosyaları

    static let gunlukDosyalari = ["Gozcu-payda.log", "Gozcu-yanitlar.log", "Gozcu-cumle.log", "Gozcu-kisayol.log"]

    /// Her günlük dosyasının son satırları (maskeli).
    static func gunlukKuyruklari(satir: Int) -> String {
        let klasor = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs")
        var parcalar: [String] = []
        for ad in gunlukDosyalari {
            let yol = klasor.appendingPathComponent(ad)
            guard let tutamac = try? FileHandle(forReadingFrom: yol) else { continue }
            defer { try? tutamac.close() }
            let boyut = (try? tutamac.seekToEnd()) ?? 0
            try? tutamac.seek(toOffset: boyut > 200_000 ? boyut - 200_000 : 0)
            guard let veri = try? tutamac.readToEnd(), let metin = String(data: veri, encoding: .utf8) else { continue }
            let son = metin.split(separator: "\n", omittingEmptySubsequences: true).suffix(satir)
            parcalar.append("--- \(ad) ---\n" + RaporKurallari.maskele(son.joined(separator: "\n")))
        }
        return parcalar.joined(separator: "\n")
    }

    // MARK: - Kalıcı durum

    private func kaliciYukle() {
        if let veri = try? Data(contentsOf: durumDosyasi), let k = try? JSONDecoder().decode(Kalici.self, from: veri) { kalici = k }
    }

    private func kaliciKaydet() {
        try? FileManager.default.createDirectory(at: klasor, withIntermediateDirectories: true)
        if let veri = try? JSONEncoder().encode(kalici) { try? veri.write(to: durumDosyasi, options: .atomic) }
    }

    // MARK: - Sınama yardımcıları (yalnız --rapor-dene / --rapor-sinama)

    /// Sınama: raporlayıcıyı zamanlayıcısız çalışır duruma getirir.
    func sinamaIcinBaslat() {
        durum.sync {
            otomatikGonder = false
            kaliciYukle()
            _ = kurulum()
            calisiyor = true
            baslangic = Date()
        }
    }

    func sinamaGunluk(_ kaynak: String, _ satir: String) { gunluk(kaynak, satir); durum.sync {} }
    func sinamaGonder() { durum.sync {}; ag.sync { gonder() } }
    func sinamaKomutYokla() { ag.sync { komutYokla() }; durum.sync {} }
    func sinamaKuyruk() -> [String] {
        durum.sync {}
        return ((try? FileManager.default.contentsOfDirectory(atPath: kuyrukKlasoru.path)) ?? []).filter { $0.hasSuffix(".json") }.sorted()
    }
    func sinamaCokmeTara(_ klasor: URL) { durum.sync { cokmeleriTara(klasor: klasor) } }
    func sinamaOkuma(_ olay: PaydaOkumaOlayi, iz: String, zaman: Date) {
        durum.sync {
            let sonuc = izleyici.isle(olay, simdi: zaman)
            sonOkumaIzi = RaporKurallari.maskele(iz)
            if let satir = sonuc.durumSatiri { karaKutuEkle(satir, kaynak: "okuma", zaman: zaman) }
            if let eksik = sonuc.eksik {
                rapor(.eksik, imza: eksik.imza, ozet: eksik.ozet, ek: ["okumaIzi": sonOkumaIzi])
            }
        }
    }

    /// `--rapor-dene`: tek bir `tani` raporu (sürüm sonu "-sinama") doğrudan gönderir; (durum kodu, id).
    func denemeGonder() -> (Int?, String) {
        let govde: [String: Any] = durum.sync {
            karaKutuEkle("rapor denemesi başladı", kaynak: "deneme", zaman: Date())
            karaKutuEkle("örnek müşteri +41 79 123 45 67 okundu (maskelenmeli)", kaynak: "deneme", zaman: Date())
            karaKutuEkle("örnek e-posta deneme@example.com (maskelenmeli)", kaynak: "deneme", zaman: Date())
            return yuk(.tani, imza: "tani/deneme", ozet: "rapor denemesi (+90 505 123 45 67 maskelenmeli)",
                       ek: ["deneme": true, "cihazSaati": ISO8601DateFormatter().string(from: Date())],
                       iz: karaKutu.joined(separator: "\n"), istek: nil, sayi: 1, olay: Date(), surumEki: "-sinama")
        }
        let id = RaporKurallari.kimlik(kurulum: durum.sync { kurulum() }, ms: Int64(Date().timeIntervalSince1970 * 1000),
                                       rastgele: String(UUID().uuidString.prefix(4)))
        guard let adres, let veri = try? JSONSerialization.data(withJSONObject: govde, options: [.sortedKeys]) else { return (nil, id) }
        let (kod, _) = ag.sync { istek("PUT", "\(adres)/raporlar/\(id).json", govde: veri) }
        return (kod, id)
    }

    /// `--rapor-dene`: komut kayıtlarını bir kez okur (yanıt göndermez).
    func denemeKomutlar() -> [String] {
        guard let adres else { return ["adres yok"] }
        let kimlik = durum.sync { kurulum() }
        return [kimlik, "hepsi"].map { hedef in
            let (kod, veri) = ag.sync { istek("GET", "\(adres)/komutlar/\(hedef).json", govde: nil) }
            let metin = veri.flatMap { String(data: $0, encoding: .utf8) } ?? "-"
            return "komutlar/\(hedef == kimlik ? "{kurulum}" : hedef): HTTP \(kod.map(String.init) ?? "yok") · \(metin)"
        }
    }
}
