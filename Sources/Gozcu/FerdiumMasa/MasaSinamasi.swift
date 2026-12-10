import AppKit
import ApplicationServices
import GozcuCore

/// `Gozcu --masa-sinama`: Ferdium Masası'nı GERÇEK pencerelerle uçtan uca sınar; kullanıcının Ferdium'una ve
/// Safari'sine dokunmaz. Sahte Ferdium (ayrı süreç, saydam pencereler) kullanılır; Gözcü panelleri de saydamdır.
/// Uygulama etkinleştirilmez (klavye odağı kullanıcıda kalır); bu da sınanır.
@MainActor
enum MasaSinamasi {
    static func calistir() -> Int32 {
        var basarisiz = 0
        func kontrol(_ tamam: Bool, _ ad: String, _ ayrinti: @autoclosure () -> String = "") {
            print("\(tamam ? "✓" : "✗") \(ad)\(tamam ? "" : " — \(ayrinti())")")
            if !tamam { basarisiz += 1 }
        }
        func bekle(_ saniye: Double) { RunLoop.main.run(until: Date().addingTimeInterval(saniye)) }
        func bekle(enCok saniye: Double, _ kosul: () -> Bool) -> Bool {
            let son = Date().addingTimeInterval(saniye)
            while Date() < son {
                if kosul() { return true }
                RunLoop.main.run(until: Date().addingTimeInterval(0.1))
            }
            return kosul()
        }
        func yakin(_ a: CGRect?, _ b: CGRect, _ pay: CGFloat = 3) -> Bool {
            guard let a else { return false }
            return abs(a.minX - b.minX) <= pay && abs(a.minY - b.minY) <= pay && abs(a.width - b.width) <= pay && abs(a.height - b.height) <= pay
        }

        guard AXIsProcessTrusted() else { print("✗ erişilebilirlik izni yok (bu süreç için)"); return 1 }

        // Örnek klasörler
        let kok = FileManager.default.temporaryDirectory.appendingPathComponent("masa-sinama-\(getpid())", isDirectory: true)
        let elena = kok.appendingPathComponent("Elena", isDirectory: true)
        let fotolar = elena.appendingPathComponent("Fotolar", isDirectory: true)
        let sena = kok.appendingPathComponent("Sena", isDirectory: true)
        try? FileManager.default.createDirectory(at: fotolar, withIntermediateDirectories: true)
        try? FileManager.default.createDirectory(at: sena, withIntermediateDirectories: true)
        try? Data("a".utf8).write(to: sena.appendingPathComponent("not.txt"))
        defer { try? FileManager.default.removeItem(at: kok) }

        // Sahte Ferdium
        let surec = Process()
        surec.executableURL = Bundle.main.executableURL
        surec.arguments = ["--sahte-ferdium"]
        let girdi = Pipe()
        let cikti = Pipe()
        surec.standardInput = girdi
        surec.standardOutput = cikti
        do { try surec.run() } catch { print("✗ sahte Ferdium başlamadı: \(error)"); return 1 }
        defer { if surec.isRunning { surec.terminate() } }
        func gonder(_ komut: String) { girdi.fileHandleForWriting.write(Data((komut + "\n").utf8)) }
        let ilkSatir = String(data: cikti.fileHandleForReading.availableData, encoding: .utf8) ?? ""
        guard ilkSatir.hasPrefix("hazir"), let app = NSRunningApplication(processIdentifier: surec.processIdentifier) else {
            print("✗ sahte Ferdium hazır değil: \(ilkSatir)"); return 1
        }
        let pid = app.processIdentifier
        let sahteAX = MasaAX.uygulama(pid)
        func pencere(_ parca: String) -> AXUIElement? {
            MasaAX.pencereler(sahteAX).first { (MasaAX.metin($0, kAXTitleAttribute) ?? "").contains(parca) }
        }
        _ = bekle(enCok: 3) { pencere("Ferdium") != nil && pencere("Supertext") != nil }
        guard let anaPencere = pencere("Ferdium"), let ceviriPencere = pencere("Supertext") else {
            print("✗ sahte pencereler erişilebilirlikte yok"); return 1
        }

        let ekran = NSScreen.screens.count > 1 ? NSScreen.screens[1] : NSScreen.screens[0]
        print("ekran: \(ekran.localizedName) \(Int(ekran.frame.width))×\(Int(ekran.frame.height)) · sahte Ferdium pid \(pid)")
        let onceOnde = NSWorkspace.shared.frontmostApplication?.processIdentifier

        let masa = FerdiumMasasi(kalici: false)
        masa.hedefBul = { app }
        masa.dockAdi = nil
        masa.gorunmez = true
        masa.etkinlestirmeKapali = true
        masa.ekranZorla = ekran
        masa.safariPid = { pid }
        masa.ceviriBulucu = {
            MasaAX.pencereler(MasaAX.uygulama(pid)).first { (MasaAX.metin($0, kAXTitleAttribute) ?? "").contains("Supertext") }
        }
        masa.ceviriAcici = { _ in "sınama" }
        var ayar = MasaAyarlari()
        ayar.acik = true
        ayar.klasorler = ["Elena": elena.path, "Sena": sena.path]
        masa.ayarlar = ayar
        masa.baslat()

        // 1) Açılış: sahte Ferdium önde değil → şerit; Ferdium gizli, çeviri Dock'ta.
        kontrol(bekle(enCok: 3) { app.isHidden }, "açılışta Ferdium gizlendi (sakin hal)", "gizli=\(app.isHidden)")
        kontrol(bekle(enCok: 2) { MasaAX.kucukMu(ceviriPencere) }, "çeviri penceresi Dock'a çekildi")
        kontrol(masa.serit.gorunur && !masa.klasorPaneli.gorunur, "yalnız şerit görünür",
                "şerit=\(masa.serit.gorunur) klasör=\(masa.klasorPaneli.gorunur)")
        kontrol(bekle(enCok: 3) { masa.aktifHesap == "Elena" }, "gizliyken açık hesap okunur (Elena)", "\(masa.aktifHesap ?? "-")")
        kontrol(bekle(enCok: 4) { masa.hesaplar.map(\.ad) == ["Elena", "Sarah", "Sena"] }, "gizliyken kenar çubuğu okunur",
                "\(masa.hesaplar.map(\.ad))")
        let yeniUygulamaOgesi = MasaAX.uygulama(pid)
        print("  bilgi: gizli uygulamada yeni sorguyla pencere sayısı = \(MasaAX.pencereler(yeniUygulamaOgesi).count)")

        // 2) Yapışkan klasör
        kontrol(masa.gezgin.konum?.standardizedFileURL == elena.standardizedFileURL && masa.gezgin.ogeler.map(\.ad) == ["Fotolar"],
                "Elena'nın klasörü açık", "\(masa.gezgin.konum?.path ?? "-") \(masa.gezgin.ogeler.map(\.ad))")
        masa.gezgin.ac(fotolar)
        gonder("baslik Ferdium - Sena - WhatsApp")
        kontrol(bekle(enCok: 3) { masa.aktifHesap == "Sena" }, "Ferdium'da Sena'ya geçince hesap değişir")
        kontrol(masa.gezgin.konum?.standardizedFileURL == sena.standardizedFileURL && masa.gezgin.ogeler.map(\.ad) == ["not.txt"],
                "klasör Sena'nınkine atladı", "\(masa.gezgin.konum?.lastPathComponent ?? "-")")
        gonder("baslik Ferdium - Elena - WhatsApp")
        kontrol(bekle(enCok: 3) { masa.gezgin.konum?.lastPathComponent == "Fotolar" }, "Elena'ya dönünce kalınan alt klasör (Fotolar)")

        // 3) Yeni ileti (nokta rozeti, sahibin Ferdium'undaki gibi) → masa öne (etkinleştirmeden)
        gonder("rozet Sena •")
        kontrol(bekle(enCok: 5) { masa.hal == .calisma }, "Sena'ya yeni ileti → masa açıldı", "hal=\(masa.hal) \(masa.hesaplar)")
        kontrol(masa.sonBildirim == "Sena", "son bildirim Sena")
        let alan = masa.yanEkranAlani()
        let duzen = MasaDuzeni.varsayilan(alan: alan, ferdiumSagda: ekran.frame.midX < (NSScreen.screens.first?.frame.midX ?? 0) || ekran == NSScreen.screens.first)
        kontrol(bekle(enCok: 3) { !app.isHidden && yakin(MasaAX.cerceve(anaPencere), duzen.ferdium) },
                "Ferdium yan ekranda yerinde", "\(MasaAX.cerceve(anaPencere).map { "\($0)" } ?? "-") ≠ \(duzen.ferdium)")
        kontrol(bekle(enCok: 2) { !MasaAX.kucukMu(ceviriPencere) && yakin(MasaAX.cerceve(ceviriPencere), duzen.ceviri) },
                "çeviri penceresi Dock'tan döndü, yerinde", "\(MasaAX.cerceve(ceviriPencere).map { "\($0)" } ?? "-") ≠ \(duzen.ceviri)")
        kontrol(masa.klasorPaneli.gorunur && yakin(masa.klasorPaneli.axCerceve, duzen.klasor) && !masa.serit.gorunur,
                "klasör paneli yerinde, şerit gizli", "\(masa.klasorPaneli.axCerceve.map { "\($0)" } ?? "-")")
        kontrol(NSWorkspace.shared.frontmostApplication?.processIdentifier == onceOnde, "klavye odağı yerinde kaldı (etkinleştirme yok)")
        if ProcessInfo.processInfo.environment["MASA_IZ"] != nil {
            print("  iz: ferdium=\(MasaAX.cerceve(anaPencere).map { "\($0)" } ?? "-") çeviri=\(MasaAX.cerceve(ceviriPencere).map { "\($0)" } ?? "-") panel=\(masa.klasorPaneli.axCerceve.map { "\($0)" } ?? "-") hal=\(masa.hal)")
            let liste = (CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]]) ?? []
            for bilgi in liste.filter({ ($0[kCGWindowLayer as String] as? Int) == 0 }).prefix(10) {
                let b = (bilgi[kCGWindowBounds as String] as? NSDictionary).flatMap { CGRect(dictionaryRepresentation: $0) } ?? .zero
                print("  iz pencere: \(bilgi[kCGWindowOwnerName as String] ?? "?") pid=\(bilgi[kCGWindowOwnerPID as String] ?? "?") katman=\(bilgi[kCGWindowLayer as String] ?? "?") alfa=\(bilgi[kCGWindowAlpha as String] ?? "?") \(b)")
            }
        }
        bekle(2.2)
        let yuvalar = [MasaAX.cerceve(anaPencere) ?? .zero, MasaAX.cerceve(ceviriPencere) ?? .zero, masa.klasorPaneli.axCerceve ?? .zero]
        let ustte = FerdiumMasasi.ustteki(yuvalar: yuvalar, ferdiumPid: pid, kendiPid: getpid(), safariPid: pid,
                                          ceviriCercevesi: MasaAX.cerceve(ceviriPencere))
        kontrol(ustte == [true, true, true] && masa.hal == .calisma,
                "Ferdium, çeviri ve klasör kendi yerlerinde en üstte; masa kendiliğinden kapanmadı",
                "en üstte bizim mi=\(ustte) hal=\(masa.hal) · \(masa.sonOlay)")

        // 4) Kullanıcı Ferdium'u daralttı → şeride inince düzen hatırlanır
        var daralmis = duzen.ferdium
        daralmis.origin.x += 120
        daralmis.size.width -= 120
        MasaAX.yerlestir(anaPencere, daralmis)
        masa.sinamaOlayi(.baskaPencereOnde(yanEkranda: true))
        kontrol(bekle(enCok: 3) { app.isHidden && MasaAX.kucukMu(ceviriPencere) && !masa.klasorPaneli.gorunur && masa.serit.gorunur },
                "yan ekranda başka pencere → şeride indi", "gizli=\(app.isHidden) küçük=\(MasaAX.kucukMu(ceviriPencere))")
        kontrol(yakin(masa.ayarlar.duzen?.ferdium, daralmis), "elle ayarlanan düzen hatırlandı", "\(masa.ayarlar.duzen.map { "\($0.ferdium)" } ?? "yok")")

        // 5) Şerit tıklaması → hatırlanan düzenle açılır
        masa.seritTiklandi()
        kontrol(bekle(enCok: 3) { masa.hal == .calisma && !app.isHidden && yakin(MasaAX.cerceve(anaPencere), daralmis) },
                "şeride tıklayınca masa hatırlanan düzenle açıldı", "\(MasaAX.cerceve(anaPencere).map { "\($0)" } ?? "-")")
        masa.sabit = true
        masa.sinamaOlayi(.baskaPencereOnde(yanEkranda: true))
        kontrol(masa.hal == .calisma, "sabitken başka pencere masayı kapatmaz")
        masa.kucult()
        kontrol(bekle(enCok: 3) { masa.hal == .sakin && app.isHidden && !masa.sabit }, "Küçült → şerit, sabitleme kalktı")
        gonder("rozet Elena 3")
        kontrol(bekle(enCok: 5) { masa.hal == .calisma && masa.sonBildirim == "Elena" }, "sayılı rozet (Elena 3) de masayı açar",
                "hal=\(masa.hal) \(masa.hesaplar)")
        masa.kucult()
        kontrol(bekle(enCok: 3) { masa.hal == .sakin && app.isHidden }, "yeniden şeride indi")

        // 6) Kapatınca her şey geri gelir
        masa.ayarlar.acik = false
        kontrol(bekle(enCok: 3) { !app.isHidden && !MasaAX.kucukMu(ceviriPencere) && !masa.serit.gorunur && !masa.klasorPaneli.gorunur },
                "masa kapatılınca Ferdium ve çeviri penceresi geri geldi, paneller kapandı")
        masa.durdur()
        gonder("cik")
        surec.waitUntilExit()
        kontrol(NSWorkspace.shared.frontmostApplication?.processIdentifier == onceOnde, "sınama boyunca öndeki uygulama değişmedi")
        print(basarisiz == 0 ? "MASA SINAMASI GEÇTİ" : "MASA SINAMASI KALDI: \(basarisiz)")
        return basarisiz == 0 ? 0 : 1
    }
}
