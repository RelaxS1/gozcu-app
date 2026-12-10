import AppKit
import ApplicationServices
import GozcuCore

/// Ferdium Masası: Ferdium'un parçası gibi davranan ama ona eklenti olmayan yan ekran düzeni.
///
/// Sakin halde yan ekranda yalnız küçük bir şerit (hesaplar ve okunmamış sayıları) durur; Ferdium gizli, çeviri
/// penceresi Dock'ta, klasör kapalı. Yeni ileti gelince, Ferdium'a ya da şeride tıklanınca Ferdium + Safari çevirileri +
/// açık hesabın klasörü yan ekranda öne gelir. Klasör Ferdium'da açık hesaba yapışıktır.
/// Ferdium'dan yalnız açık hesabın adı ve kenar rozetleri okunur; sohbet içeriği okunmaz.
@MainActor
final class FerdiumMasasi: ObservableObject {
    static let ferdiumKimligi = "org.ferdium.ferdium-app"
    private static let anahtar = "ferdiumMasasi"

    @Published var ayarlar: MasaAyarlari {
        didSet {
            guard ayarlar != oldValue else { return }
            if kalici, let veri = try? JSONEncoder().encode(ayarlar) { UserDefaults.standard.set(veri, forKey: Self.anahtar) }
            ayarDegisti(oldValue)
        }
    }
    @Published private(set) var hal: MasaHali = .sakin
    @Published private(set) var hesaplar: [FerdiumHesap] = []
    @Published private(set) var aktifHesap: String?
    @Published private(set) var ferdiumCalisiyor = false
    @Published private(set) var sonOlay = ""
    @Published private(set) var ceviriDurumu = ""
    @Published private(set) var sonBildirim: String?
    @Published private(set) var toplamOkunmamis = 0
    /// Sayısız (nokta) okunmamış var mı.
    @Published private(set) var yeniNokta = false
    @Published var sabit = false { didSet { karar.sabit = sabit } }
    let gezgin = KlasorGezgini()

    // Sınama kancaları (gerçek kullanımda varsayılanlar).
    let kalici: Bool
    var hedefBul: () -> NSRunningApplication? = {
        NSRunningApplication.runningApplications(withBundleIdentifier: FerdiumMasasi.ferdiumKimligi).first
    }
    var ceviriBulucu: @Sendable () -> AXUIElement? = { SafariCeviri.pencere() }
    var ceviriAcici: @Sendable ([String]) -> String = { SafariCeviri.ac($0) }
    var safariPid: () -> pid_t? = { SafariCeviri.safari?.processIdentifier }
    var dockAdi: String? = "Ferdium"
    /// Yalnız sınama: Dock rozetini bundan oku.
    var dockOkuyucu: (@Sendable () -> String?)?
    /// Payda müşteri kartı (görünürse hesap pencereciği ona bağlanır).
    var kartPenceresi: (() -> NSWindow?)? = { PaydaPanels.etkinKart }
    var etkinlestirmeKapali = false
    var ekranZorla: NSScreen?
    var gorunmez = false

    private var karar = MasaKarari()
    private let kuyruk = DispatchQueue(label: "gozcu.ferdium-masasi", qos: .userInitiated)
    private let acmaKuyrugu = DispatchQueue(label: "gozcu.ferdium-masasi.ceviri", qos: .utility)
    private let durum = KuyrukDurumu()
    private var okuyucu: FerdiumOkuyucu?
    private var hedef: NSRunningApplication?
    private var zamanlayici: Timer?
    private var tur = 0
    private var okumaSuruyor = false
    private var sonRozet: String?
    private var sonOn: String?
    private var acilis = Date.distantPast
    /// Masa açıldıktan sonra yuvalardan hangileri en az bir kez bizdeydi (Ferdium, çeviri, klasör).
    private var ustteTaban: [Bool]?
    /// Sakin halde hesap pencereciği görünmeli mi (masa çalışırken ve kapalıyken değil).
    private var seritIstenir = false
    private var sonDuzen: MasaDuzeni?
    private var gizledik = false
    private var gozlemciler: [(NotificationCenter, NSObjectProtocol)] = []
    /// Masa dışına yapılan fare tıklamalarını izleyen genel izleyici (yalnız kalıcı örnekte).
    private var tiklamaIzleyici: Any?
    /// Çeviri penceresinin son okunan yeri (tıklamanın çeviriye mi geldiğini anlamak için).
    private var sonCeviriCercevesi: CGRect?
    private(set) lazy var klasorPaneli = KlasorPaneli(masa: self)
    private(set) lazy var serit = MasaSeridi(masa: self)

    /// Yalnız masa kuyruğunda kullanılan erişilebilirlik öğeleri.
    final class KuyrukDurumu: @unchecked Sendable {
        var ceviri: AXUIElement?
    }

    init(kalici: Bool = true) {
        self.kalici = kalici
        // Sınama/önizleme örneği (kalıcı değil) gerçek Ferdium'a ve Safari'ye ASLA dokunmaz: hedefi açıkça verilmelidir.
        if !kalici {
            hedefBul = { nil }
            ceviriBulucu = { nil }
            ceviriAcici = { _ in "sınama" }
            safariPid = { nil }
            dockAdi = nil
            kartPenceresi = nil
        }
        if kalici, let veri = UserDefaults.standard.data(forKey: Self.anahtar),
           let kayitli = try? JSONDecoder().decode(MasaAyarlari.self, from: veri) {
            ayarlar = kayitli
        } else {
            ayarlar = MasaAyarlari()
        }
        karar = MasaKarari(bildirimdeAc: ayarlar.bildirimdeAc)
    }

    var calisiyor: Bool { okuyucu != nil }

    // MARK: - Başlat / durdur

    func baslat() {
        guard gozlemciler.isEmpty else { return }
        let calisma = NSWorkspace.shared.notificationCenter
        for ad in [NSWorkspace.didLaunchApplicationNotification, NSWorkspace.didTerminateApplicationNotification,
                   NSWorkspace.didActivateApplicationNotification] {
            let gozlemci = calisma.addObserver(forName: ad, object: nil, queue: .main) { [weak self] bildirim in
                let app = bildirim.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
                let isim = bildirim.name
                MainActor.assumeIsolated { self?.uygulamaOlayi(isim, app) }
            }
            gozlemciler.append((calisma, gozlemci))
        }
        let ekran = NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification,
                                                           object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.ekranlarDegisti() }
        }
        gozlemciler.append((NotificationCenter.default, ekran))
        // Sınama/önizleme örneği gerçek tıklamaları dinlemez (kullanıcının tıklamaları sınamayı bozmasın).
        if kalici, tiklamaIzleyici == nil {
            tiklamaIzleyici = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] olay in
                guard let cg = olay.cgEvent,
                      TiklamaHedefi.kullaniciTiklamasi(kaynakPid: cg.getIntegerValueField(.eventSourceUnixProcessID),
                                                       kullaniciVerisi: cg.getIntegerValueField(.eventSourceUserData)) else { return }
                let konum = cg.location
                MainActor.assumeIsolated { _ = self?.disTiklama(konum) }
            }
        }
        tazele()
    }

    /// Gözcü kapanırken: gizlediğimiz Ferdium'u ve küçülttüğümüz çeviri penceresini geri getir.
    func durdur() {
        for (merkez, gozlemci) in gozlemciler { merkez.removeObserver(gozlemci) }
        gozlemciler.removeAll()
        if let tiklamaIzleyici { NSEvent.removeMonitor(tiklamaIzleyici) }
        tiklamaIzleyici = nil
        kapat(geriAl: true)
    }

    /// Ayar açık ve Ferdium çalışıyorsa masayı çalıştır, değilse kapat.
    private func tazele() {
        let app = ayarlar.acik ? hedefBul() : nil
        if let app, !app.isTerminated {
            if hedef?.processIdentifier != app.processIdentifier { kapat(geriAl: false); calistir(app) }
        } else if calisiyor {
            kapat(geriAl: true)
        }
        ferdiumCalisiyor = hedefBul() != nil
    }

    private func calistir(_ app: NSRunningApplication) {
        hedef = app
        ferdiumCalisiyor = true
        okuyucu = FerdiumOkuyucu(pid: app.processIdentifier, dockAdi: dockAdi)
        karar = MasaKarari(bildirimdeAc: ayarlar.bildirimdeAc)
        karar.sabit = sabit
        sonOn = nil
        sonRozet = nil
        tur = 0
        hal = .sakin
        let zamanlayici = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.turAt() }
        }
        zamanlayici.tolerance = 0.15
        RunLoop.main.add(zamanlayici, forMode: .common)
        self.zamanlayici = zamanlayici
        ceviriyiHazirla(gecikme: app.isFinishedLaunching ? 0 : 4)
        olay("masa çalışıyor")
        if app.isActive { uygula(karar.isle(.ferdiumOnde)) } else { uygula(.sakineDon(neden: "açılış")) }
        turAt(tetik: true)
    }

    private func kapat(geriAl: Bool) {
        zamanlayici?.invalidate()
        zamanlayici = nil
        okumaSuruyor = false
        if geriAl {
            if gizledik, let hedef, !hedef.isTerminated { hedef.unhide() }
            let durum = self.durum
            kuyruk.async { if let ceviri = durum.ceviri { MasaAX.kucult(ceviri, false) } }
        }
        gizledik = false
        if okuyucu != nil {
            klasorPaneli.gizle()
            seritIstenir = false; serit.gizle()
        }
        okuyucu = nil
        hedef = nil
        hal = .sakin
        hesaplar = []
    }

    private func uygulamaOlayi(_ ad: Notification.Name, _ app: NSRunningApplication?) {
        switch ad {
        case NSWorkspace.didLaunchApplicationNotification:
            if app?.bundleIdentifier == Self.ferdiumKimligi || app?.processIdentifier == hedefBul()?.processIdentifier { tazele() }
        case NSWorkspace.didTerminateApplicationNotification:
            guard let app, app.processIdentifier == hedef?.processIdentifier else {
                if app?.bundleIdentifier == Self.ferdiumKimligi { ferdiumCalisiyor = hedefBul() != nil }
                return
            }
            uygula(karar.isle(.ferdiumKapandi))
            olay("Ferdium kapandı")
            gizledik = false
            kapat(geriAl: false)
            ferdiumCalisiyor = false
        default:
            if calisiyor { turAt(tetik: true) }
        }
    }

    private func ayarDegisti(_ eski: MasaAyarlari) {
        karar.bildirimdeAc = ayarlar.bildirimdeAc
        if ayarlar.acik != eski.acik {
            tazele()
            if !ayarlar.acik { olay("masa kapatıldı") }
            return
        }
        if ayarlar.klasorler != eski.klasorler { gezgin.hesabaGec(aktifHesap, kok: ayarlar.klasor(aktifHesap)) }
        if ayarlar.ekranAdi != eski.ekranAdi, hal == .calisma { masayiAc(etkinlestir: false) }
        if ayarlar.ekranAdi != eski.ekranAdi, hal == .sakin { serit.konumla(sifirla: true) }
    }

    private func ekranlarDegisti() {
        guard calisiyor else { return }
        if hal == .calisma { masayiAc(etkinlestir: false) } else { serit.konumla(sifirla: false) }
    }

    // MARK: - Kullanıcı eylemleri

    /// Şeride tıklandı; bir hesabın adına tıklandıysa masa o hesapla açılır.
    func seritTiklandi(hesap: String? = nil) { uygula(karar.isle(.seritTiklandi), hesap: hesap) }

    func kucult() { uygula(karar.isle(.kucult)); sabit = karar.sabit }

    func simdiGoster() {
        guard calisiyor else { return }
        uygula(karar.elleAc())
    }

    /// Yalnız önizleme: Ferdium olmadan örnek durum.
    func onizlemeKur(hesap: String, hesaplar: [FerdiumHesap], sonBildirim: String?) {
        aktifHesap = hesap
        self.hesaplar = hesaplar
        self.sonBildirim = sonBildirim
        toplamOkunmamis = hesaplar.reduce(0) { $0 + $1.okunmamis }
        yeniNokta = hesaplar.contains { $0.nokta }
        ferdiumCalisiyor = true
        hal = .calisma
        olay("masa açıldı · yeni ileti: Elena")
    }

    /// Yalnız sınama: karar makinesine olay ver.
    func sinamaOlayi(_ olay: MasaKarari.Olay) { uygula(karar.isle(olay)) }

    /// Masa açıkken `konum`a (AX/CG koordinatı) yapılan tıklama neye geldi? Masa kapalıysa nil. Yan etkisi yoktur.
    func tiklamaHedefi(_ konum: CGPoint) -> TiklamaHedefi? {
        guard hal == .calisma, let okuyucu else { return nil }
        return TiklamaHedefi.belirle(nokta: konum, pencereler: Self.ekrandakiPencereler(), ferdiumPid: okuyucu.pid,
                                     kendiPid: getpid(), safariPid: safariPid(), ceviriCercevesi: sonCeviriCercevesi,
                                     yanEkran: yanEkranAlani())
    }

    /// Kullanıcının masa açıkken yaptığı tıklama: masanın dışındaysa masa şeride iner (sabitse inmez).
    /// Açılıştan hemen sonraki tıklama (zaten yolda olan) sayılmaz.
    @discardableResult
    func disTiklama(_ konum: CGPoint) -> TiklamaHedefi? {
        guard Date().timeIntervalSince(acilis) > 0.4, let hedef = tiklamaHedefi(konum) else { return nil }
        if hedef == .disari { uygula(karar.isle(.disariTiklandi)) }
        return hedef
    }

    func duzeniSifirla() {
        ayarlar.duzen = nil
        if hal == .calisma { masayiAc(etkinlestir: false) }
    }

    func klasorSec(_ hesap: String) {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.canCreateDirectories = true
        panel.prompt = "Seç"
        panel.message = "\(hesap) hesabının klasörünü seç"
        if let mevcut = ayarlar.klasor(hesap) { panel.directoryURL = mevcut }
        NSApp.activate(ignoringOtherApps: true)
        guard panel.runModal() == .OK, let url = panel.url else { return }
        ayarlar.klasorler[hesap] = url.path
    }

    func klasoruKaldir(_ hesap: String) { ayarlar.klasorler[hesap] = nil }

    func ceviriyiSimdiAc() {
        let acici = ceviriAcici
        let adresler = ayarlar.ceviriAdresleri
        ceviriDurumu = "Açılıyor…"
        acmaKuyrugu.async { [weak self] in
            let sonuc = acici(adresler)
            DispatchQueue.main.async { MainActor.assumeIsolated { self?.ceviriDurumu = sonuc } }
        }
    }

    /// Ferdium açılınca: çeviri penceresi yoksa Safari'de aç (açıksa dokunma).
    private func ceviriyiHazirla(gecikme: Double) {
        let bul = ceviriBulucu
        let acici = ceviriAcici
        let adresler = ayarlar.ceviriAdresleri
        let durum = self.durum
        acmaKuyrugu.asyncAfter(deadline: .now() + gecikme) { [weak self] in
            if let bulunan = bul() {
                self?.kuyruk.async { durum.ceviri = bulunan }
                DispatchQueue.main.async { MainActor.assumeIsolated { self?.ceviriDurumu = "Çeviri penceresi hazır." } }
                return
            }
            let sonuc = acici(adresler)
            Thread.sleep(forTimeInterval: 1.5)
            let yeni = bul()
            self?.kuyruk.async { durum.ceviri = yeni }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard let self else { return }
                    self.ceviriDurumu = sonuc
                    // Sakin haldeyken yeni açılan pencere de yan ekranı kaplamasın.
                    if self.hal == .sakin, let yeni { self.kuyruk.async { MasaAX.kucult(yeni, true) } }
                }
            }
        }
    }

    // MARK: - Tur (0,5 sn): açık hesap, rozetler, öndeki pencere

    private func turAt(tetik: Bool = false) {
        guard let okuyucu, let hedef, !okumaSuruyor, !hedef.isTerminated else { return }
        tur += 1
        let onPid = NSWorkspace.shared.frontmostApplication?.processIdentifier
        let kenarZamani = tetik || tur % 6 == 1
        let calismada = hal == .calisma && Date().timeIntervalSince(acilis) > 1.5
        let alan = yanEkranAlani()
        let safariPid = self.safariPid()
        let kendiPid = getpid()
        let durum = self.durum
        let bul = ceviriBulucu
        let oncekiRozet = sonRozet
        let dockOku = dockOkuyucu
        let safariOnde = onPid != nil && onPid == safariPid
        let klasorCercevesi = klasorPaneli.gorunur ? klasorPaneli.axCerceve : nil
        okumaSuruyor = true
        kuyruk.async { [weak self] in
            let hesap = okuyucu.hesapAdi()
            let rozet = dockOku?() ?? okuyucu.dockRozeti()
            let kenarOku = kenarZamani || (rozet != nil && rozet != oncekiRozet)
            let kenar = kenarOku ? okuyucu.kenar() : nil
            var ceviriOnde = false
            var ustte: [Bool]?
            var ceviriYeri: CGRect?
            if calismada || safariOnde {
                if !MasaAX.gecerli(durum.ceviri) { durum.ceviri = bul() }
            }
            if safariOnde, let safariPid {
                let odak = MasaAX.odakPencere(MasaAX.uygulama(safariPid, zamanAsimi: 0.25))
                ceviriOnde = MasaAX.ayni(odak, durum.ceviri)
            }
            if calismada {
                let ceviriCercevesi = durum.ceviri.flatMap { MasaAX.kucukMu($0) ? nil : MasaAX.cerceve($0) }
                ceviriYeri = ceviriCercevesi
                let ferdiumCercevesi = okuyucu.anaPencere().flatMap(MasaAX.cerceve)
                let yuvalar = [ferdiumCercevesi, ceviriCercevesi, klasorCercevesi].map { $0.flatMap { $0.intersects(alan) ? $0 : nil } ?? .zero }
                ustte = Self.ustteki(yuvalar: yuvalar, ferdiumPid: okuyucu.pid, kendiPid: kendiPid,
                                     safariPid: safariPid, ceviriCercevesi: ceviriCercevesi)
            }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    self?.okumaGeldi(hesap: hesap, rozet: rozet, kenar: kenar, kenarOkundu: kenarOku, onPid: onPid,
                                     ceviriOnde: ceviriOnde, ustte: ustte, ceviriYeri: ceviriYeri, ferdiumPid: okuyucu.pid,
                                     safariPid: safariPid)
                }
            }
        }
    }

    private func okumaGeldi(hesap: String?, rozet: String?, kenar: [FerdiumHesap]?, kenarOkundu: Bool, onPid: pid_t?,
                            ceviriOnde: Bool, ustte: [Bool]?, ceviriYeri: CGRect?, ferdiumPid: pid_t, safariPid: pid_t?) {
        okumaSuruyor = false
        guard okuyucu?.pid == ferdiumPid else { return }
        if let ceviriYeri { sonCeviriCercevesi = ceviriYeri }
        // Yapışkan klasör: Ferdium'da hesap değişince klasör de değişir (okunamayan anlarda eski hesap kalır).
        if let hesap, hesap != aktifHesap {
            aktifHesap = hesap
            gezgin.hesabaGec(hesap, kok: ayarlar.klasor(hesap))
        }
        if let kenar, kenar != hesaplar { hesaplar = kenar }
        // Sakin halde pencerecik hep görünsün (Payda kartı gizlenip açılınca karta bağlanır/ayrılır).
        if hal == .sakin, seritIstenir { serit.goster() }
        if let rozet { sonRozet = rozet }
        let seviyeler = kenar.map { Dictionary($0.map { ($0.ad, $0.seviye) }, uniquingKeysWith: +) }
        if kenarOkundu || rozet != nil {
            uygula(karar.isle(.okunmamis(seviyeler, toplam: rozet.map(FerdiumHesap.seviye(dockRozeti:)))))
        }
        if sonBildirim != karar.sonBildirim { sonBildirim = karar.sonBildirim }
        // Ferdium gizliyken kenar çubuğu bayat kalır; Dock rozeti tazedir: özet ikisinin büyüğü.
        let toplam = max(sonRozet.flatMap(FerdiumKenarOkuma.rozetSayisi) ?? 0, hesaplar.reduce(0) { $0 + $1.okunmamis })
        if toplamOkunmamis != toplam { toplamOkunmamis = toplam }
        let nokta = hesaplar.contains { $0.nokta } || (sonRozet.map(FerdiumKenarOkuma.noktaMi) ?? false)
        if yeniNokta != nokta { yeniNokta = nokta }
        // Yan ekranda masanın üstüne başka bir pencere geldi.
        // Masanın bir yuvası bizdeyken (Ferdium, çeviri, klasör en üstteyken) başka pencere üstüne geldiyse kullanıcı başka
        // işe geçmiştir. Açılıştan beri örtülü kalan yuva (yan ekranda çalışılan pencere) masayı kapatmaz.
        if let ustte, hal == .calisma {
            if let taban = ustteTaban, zip(taban, ustte).contains(where: { $0 && !$1 }) {
                uygula(karar.isle(.baskaPencereOnde(yanEkranda: true)))
            } else {
                ustteTaban = zip(ustteTaban ?? ustte, ustte).map { $0 || $1 }
            }
        }
        // Öndeki uygulama değişti.
        let onKimlik: String? = onPid.map { pid in
            if pid == ferdiumPid { return "ferdium" }
            if pid == getpid() { return "gozcu" }
            if pid == safariPid { return ceviriOnde ? "ceviri" : "safari" }
            return "\(pid)"
        }
        if let onKimlik, onKimlik != sonOn {
            sonOn = onKimlik
            switch onKimlik {
            case "ferdium": uygula(karar.isle(.ferdiumOnde))
            case "gozcu", "ceviri": break
            default: uygula(karar.isle(.baskaPencereOnde(yanEkranda: false)))
            }
        }
    }

    /// Masanın yuvalarından (Ferdium, çeviri, klasör pencerelerinin şu anki yerleri) birinde en üstteki pencere
    /// masaya ait değil mi? Yuvanın en az %30'unu kaplayan ilk normal pencereye bakılır.
    /// Her yuva için en üstteki pencerenin masaya ait olup olmadığı (yuvada pencere yoksa true).
    nonisolated static func ustteki(yuvalar: [CGRect], ferdiumPid: pid_t, kendiPid: pid_t, safariPid: pid_t?,
                                    ceviriCercevesi: CGRect?) -> [Bool] {
        ustSahipleri(yuvalar).map { sahip in
            guard let sahip else { return true }
            if sahip.pid == ferdiumPid || sahip.pid == kendiPid { return true }
            if sahip.pid == safariPid, let c = ceviriCercevesi, abs(c.minX - sahip.cerceve.minX) < 4, abs(c.minY - sahip.cerceve.minY) < 4 {
                return true
            }
            return false
        }
    }

    /// Her yuvada en üstteki (yuvanın %30'undan fazlasını örten, görünür, normal katman) pencerenin sahibi ve çerçevesi.
    nonisolated static func ustSahipleri(_ yuvalar: [CGRect]) -> [(pid: pid_t, cerceve: CGRect)?] {
        let liste = ekrandakiPencereler().filter { $0.katman == 0 && $0.alfa >= 0.01 && $0.cerceve.width > 80 && $0.cerceve.height > 80 }
        return yuvalar.map { yuva in
            guard yuva.width > 0, yuva.height > 0 else { return nil }
            for pencere in liste {
                let kesisim = pencere.cerceve.intersection(yuva)
                guard !kesisim.isNull, kesisim.width * kesisim.height > 0.3 * yuva.width * yuva.height else { continue }
                return (pencere.pid, pencere.cerceve)
            }
            return nil
        }
    }

    /// Ekrandaki pencereler, önden arkaya (masaüstü öğeleri hariç).
    nonisolated static func ekrandakiPencereler() -> [(pid: Int32, katman: Int, cerceve: CGRect, alfa: Double)] {
        guard let liste = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID)
            as? [[String: Any]] else { return [] }
        return liste.compactMap { bilgi in
            guard let katman = bilgi[kCGWindowLayer as String] as? Int,
                  let sozluk = bilgi[kCGWindowBounds as String] as? NSDictionary,
                  let cerceve = CGRect(dictionaryRepresentation: sozluk),
                  let pid = (bilgi[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value else { return nil }
            return (pid, katman, cerceve, bilgi[kCGWindowAlpha as String] as? Double ?? 1)
        }
    }

    // MARK: - Haller

    private func uygula(_ eylem: MasaKarari.Eylem?, hesap secilen: String? = nil) {
        guard let eylem else { return }
        hal = karar.hal
        sabit = karar.sabit
        switch eylem {
        case let .calismaAc(neden, etkinlestir, hesap, bildirim):
            olay("masa açıldı · \(neden)")
            let gidilecek = secilen ?? hesap
            masayiAc(etkinlestir: etkinlestir && !etkinlestirmeKapali, hesap: gidilecek, hesabiBul: bildirim && gidilecek == nil)
        case let .sakineDon(neden):
            olay("şeride indi · \(neden)")
            seritteTopla()
        }
    }

    /// `hesabiBul`: yeni iletiyle açıldı ama hangi hesaba geldiği bilinmiyor (Ferdium gizliyken kenar bayattı): Ferdium
    /// görünür olunca kenar çubuğu tazelenir; seviyesi artan hesap bulunur ve ona geçilir.
    private func masayiAc(etkinlestir: Bool, hesap: String? = nil, hesabiBul: Bool = false) {
        guard let hedef, let okuyucu else { return }
        let hesapAdlari = Set(hesaplar.map(\.ad))
        let taban = Dictionary(hesaplar.map { ($0.ad, $0.seviye) }, uniquingKeysWith: max)
        let ondeki = NSWorkspace.shared.frontmostApplication
        acilis = Date()
        ustteTaban = nil
        let alan = yanEkranAlani()
        let kendiPid = getpid()
        let ondekiPid = ondeki?.processIdentifier
        let safariUygulamasi = safariPid().flatMap { NSRunningApplication(processIdentifier: $0) }
        let oneAlmaSerbest = !etkinlestir && !etkinlestirmeKapali
        let duzen = ayarlar.duzen.flatMap { $0.sigar(alan) ? $0 : nil }
            ?? MasaDuzeni.varsayilan(alan: alan, ferdiumSagda: ferdiumSagda)
        sonDuzen = duzen
        if hedef.isHidden { hedef.unhide() }
        gizledik = false
        seritIstenir = false
        serit.gizle()
        klasorPaneli.goster(axCerceve: duzen.klasor)
        let durum = self.durum
        let bul = ceviriBulucu
        kuyruk.async { [weak self] in
            // Gizlenen uygulamanın penceresi bir an sonra listeye döner.
            var pencere = okuyucu.anaPencere()
            for _ in 0..<8 where pencere == nil {
                usleep(60_000)
                pencere = okuyucu.anaPencere()
            }
            // Hesaba geçiş: Ferdium'un Servisler menüsündeki öğesine basılır (⌘1… ile aynı; pencereye tıklanmaz).
            var notlar: [String] = []
            func gec(_ ad: String) {
                guard okuyucu.hesapAdi() != ad else { return }
                guard okuyucu.hesabaGec(ad, hesaplar: hesapAdlari.union([ad])) else {
                    notlar.append("\(ad) hesabı Ferdium menüsünde bulunamadı"); return
                }
                var tamam = false
                for _ in 0..<20 where !tamam {
                    usleep(50_000)
                    tamam = okuyucu.hesapAdi() == ad
                }
                notlar.append(tamam ? "\(ad) hesabına geçildi" : "\(ad) hesabına geçiş doğrulanamadı")
            }
            if let hesap, pencere != nil { gec(hesap) }
            if let pencere {
                MasaAX.kucult(pencere, false)
                MasaAX.yerlestir(pencere, duzen.ferdium)
                MasaAX.onegetir(pencere)
            }
            if !MasaAX.gecerli(durum.ceviri) { durum.ceviri = bul() }
            if let ceviri = durum.ceviri {
                MasaAX.kucult(ceviri, false)
                MasaAX.yerlestir(ceviri, duzen.ceviri)
                MasaAX.onegetir(ceviri)
            }
            // Önde olan uygulamanın bir penceresi masanın yuvasını örtüyorsa AXRaise yetmez (etkin uygulamanın üstüne
            // çıkmaz). O uygulamanın klavye penceresi BAŞKA ekrandaysa masa uygulamaları bir an öne alınıp klavye geri
            // verilir; klavye penceresi yan ekrandaysa (kullanıcı orada çalışıyor) dokunulmaz.
            var oneAl: (ferdium: Bool, ceviri: Bool) = (false, false)
            var ortuNotu: String?
            if oneAlmaSerbest, let ondekiPid, ondekiPid != okuyucu.pid, ondekiPid != kendiPid {
                let ferdiumYuvasi = pencere.flatMap(MasaAX.cerceve) ?? .zero
                let ceviriYuvasi = durum.ceviri.flatMap(MasaAX.cerceve) ?? .zero
                let sahipler = Self.ustSahipleri([ferdiumYuvasi, ceviriYuvasi])
                let ferdiumOrtulu = sahipler[0]?.pid == ondekiPid
                let ceviriOrtulu = sahipler[1]?.pid == ondekiPid && ondekiPid != safariUygulamasi?.processIdentifier
                if ferdiumOrtulu || ceviriOrtulu {
                    let odak = MasaAX.odakPencere(MasaAX.uygulama(ondekiPid, zamanAsimi: 0.25)).flatMap(MasaAX.cerceve)
                    if let odak, !odak.intersects(alan) {
                        oneAl = (ferdiumOrtulu, ceviriOrtulu)
                    } else {
                        ortuNotu = "yan ekranda çalıştığın pencere önde kaldı; masa arkasında açıldı"
                    }
                }
            }
            var taze: [FerdiumHesap]?
            var bulunanHesap: String?
            if hesabiBul, pencere != nil {
                // Görünür olan Ferdium'un kenar çubuğu tazelenir: seviyesi artan hesap iletinin geldiği hesaptır.
                var bulunan: String?
                let son = Date().addingTimeInterval(3)
                while bulunan == nil, Date() < son {
                    usleep(150_000)
                    guard let kenar = okuyucu.kenar() else { continue }
                    taze = kenar
                    bulunan = kenar.map { (ad: $0.ad, fark: $0.seviye - (taban[$0.ad] ?? 0)) }.filter { $0.fark > 0 }
                        .sorted { $0.fark != $1.fark ? $0.fark > $1.fark : $0.ad < $1.ad }.first?.ad
                }
                if bulunan == nil, let kenar = taze {
                    // Artış görünmedi (hesapta zaten okunmamış vardı): okunmamışı olan tek hesap varsa odur.
                    let bekleyen = kenar.filter { $0.seviye > 0 }.map(\.ad)
                    if bekleyen.count == 1 { bulunan = bekleyen[0] }
                }
                if let bulunan {
                    bulunanHesap = bulunan
                    notlar.append("yeni ileti \(bulunan) hesabında")
                    gec(bulunan)
                } else {
                    notlar.append("yeni iletinin hesabı belirlenemedi, açık hesapta kalındı")
                }
            }
            if let ortuNotu { notlar.append(ortuNotu) }
            let gecis = notlar.isEmpty ? nil : notlar.joined(separator: " · ")
            let gecildi = notlar.contains { $0.hasSuffix("geçildi") }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard let self else { return }
                    if let gecis { self.olay(gecis) }
                    if let taze, taze != self.hesaplar { self.hesaplar = taze }
                    if let taze { self.karar.tabanGuncelle(Dictionary(taze.map { ($0.ad, $0.seviye) }, uniquingKeysWith: +)) }
                    if let bulunanHesap {
                        self.karar.bildirimHesabi(bulunanHesap)
                        self.sonBildirim = bulunanHesap
                    }
                    guard self.hal == .calisma else { return }
                    if oneAl.ferdium || oneAl.ceviri, let ondeki, !ondeki.isTerminated {
                        if oneAl.ferdium { hedef.activate() }
                        if oneAl.ceviri { safariUygulamasi?.activate() }
                        DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) {
                            ondeki.activate()
                            MainActor.assumeIsolated { self.klasorPaneli.onegetir() }
                        }
                        self.olay("masa \(ondeki.localizedName ?? "önde olan uygulama") penceresinin önüne alındı, klavye geri verildi")
                    }
                    if etkinlestir {
                        hedef.activate()
                    } else if gecildi, hedef.isActive, let ondeki, ondeki != hedef, !ondeki.isTerminated {
                        // Menüden geçiş Ferdium'u öne aldıysa klavye önceki uygulamaya geri verilir.
                        ondeki.activate()
                        self.olay("klavye \(ondeki.localizedName ?? "önceki uygulama")'a geri verildi")
                    }
                    self.klasorPaneli.onegetir()
                }
            }
        }
    }

    private func seritteTopla() {
        guard let hedef, let okuyucu else { return }
        let alan = yanEkranAlani()
        let panelCercevesi = klasorPaneli.gorunur ? klasorPaneli.axCerceve : nil
        let oncekiDuzen = sonDuzen
        let durum = self.durum
        let bul = ceviriBulucu
        kuyruk.async { [weak self] in
            // Gizlemeden önce son taze kenar: gizliyken bayat kalacak, temel alınır.
            let sonKenar = okuyucu.kenar()
            let ferdium = okuyucu.anaPencere().flatMap(MasaAX.cerceve)
            if !MasaAX.gecerli(durum.ceviri) { durum.ceviri = bul() }
            let ceviri = durum.ceviri.flatMap { MasaAX.kucukMu($0) ? nil : MasaAX.cerceve($0) }
            if let pencere = durum.ceviri { MasaAX.kucult(pencere, true) }
            DispatchQueue.main.async {
                MainActor.assumeIsolated {
                    guard let self, self.hal == .sakin else { return }
                    if let sonKenar {
                        self.karar.tabanGuncelle(Dictionary(sonKenar.map { ($0.ad, $0.seviye) }, uniquingKeysWith: +))
                        if sonKenar != self.hesaplar { self.hesaplar = sonKenar }
                    }
                    // Kullanıcı pencereleri yan ekranda elle ayarladıysa bu düzen hatırlanır.
                    if let ferdium, let ceviri, let panelCercevesi, oncekiDuzen != nil {
                        let yeni = MasaDuzeni(ferdium: ferdium, ceviri: ceviri, klasor: panelCercevesi)
                        if yeni.sigar(alan), yeni != oncekiDuzen { self.ayarlar.duzen = yeni }
                    }
                    self.klasorPaneli.gizle()
                    if !hedef.isHidden, !hedef.isTerminated {
                        hedef.hide()
                        self.gizledik = true
                    }
                    self.seritIstenir = true
                    self.serit.goster()
                }
            }
        }
    }

    // MARK: - Ekran

    var masaEkrani: NSScreen? {
        if let ekranZorla { return ekranZorla }
        let ekranlar = NSScreen.screens
        guard let birincil = ekranlar.first else { return nil }
        let liste = ekranlar.map { (ad: $0.localizedName, cerceve: MasaDuzeni.cevir($0.frame, birincilYukseklik: birincil.frame.height)) }
        return MasaEkrani.sec(liste, tercih: ayarlar.ekranAdi, ferdiumMerkezi: nil).map { ekranlar[$0] }
    }

    /// Masanın ekranındaki kullanılabilir alan (erişilebilirlik düzleminde).
    func yanEkranAlani() -> CGRect {
        guard let ekran = masaEkrani, let birincil = NSScreen.screens.first else { return .zero }
        return MasaDuzeni.cevir(ekran.visibleFrame, birincilYukseklik: birincil.frame.height)
    }

    /// Yan ekran ana ekranın solundaysa Ferdium sağ yarıya (ana ekrana yakın tarafa) yerleşir.
    private var ferdiumSagda: Bool {
        guard let ekran = masaEkrani, let birincil = NSScreen.screens.first, ekran != birincil else { return true }
        return ekran.frame.midX < birincil.frame.midX
    }

    private func olay(_ metin: String) {
        let saat = Date().formatted(date: .omitted, time: .standard)
        sonOlay = "\(saat) · \(metin)"
        PaydaBridge.log("ferdium masası: \(metin)")
    }
}
