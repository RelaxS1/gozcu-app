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
        // Dock rozeti gerçek Ferdium gibi: sayılı rozet varsa toplam, yalnız nokta varsa "•", yoksa boş.
        let dock = SahteDock()
        var rozetDurumu: [String: String] = [:]
        func rozet(_ ad: String, _ deger: String) {
            rozetDurumu[ad] = deger == "-" ? nil : deger
            let toplam = rozetDurumu.values.compactMap { Int($0) }.reduce(0, +)
            dock.yaz(toplam > 0 ? "\(toplam)" : rozetDurumu.isEmpty ? "" : "•")
            gonder("rozet \(ad) \(deger)")
        }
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
        var bizOneGectik: [String] = []
        let oneGecis = NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification,
                                                                         object: nil, queue: .main) { bildirim in
            let gecen = bildirim.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            if let gecen, gecen.processIdentifier == surec.processIdentifier || gecen.processIdentifier == getpid() {
                bizOneGectik.append(gecen.processIdentifier == getpid() ? "Gözcü" : "sahte Ferdium")
            }
        }
        defer { NSWorkspace.shared.notificationCenter.removeObserver(oneGecis) }
        func usttekiler(_ yuvalar: [CGRect]) -> String {
            let liste = (CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]]) ?? []
            return yuvalar.map { yuva in
                for bilgi in liste where (bilgi[kCGWindowLayer as String] as? Int) == 0 && ((bilgi[kCGWindowAlpha as String] as? Double) ?? 1) >= 0.01 {
                    let b = (bilgi[kCGWindowBounds as String] as? NSDictionary).flatMap { CGRect(dictionaryRepresentation: $0) } ?? .zero
                    guard b.width > 80, b.height > 80 else { continue }
                    let kesisim = b.intersection(yuva)
                    if !kesisim.isNull, kesisim.width * kesisim.height > yuva.width * yuva.height * 0.3 {
                        return "\(bilgi[kCGWindowOwnerName as String] ?? "?")"
                    }
                }
                return "-"
            }.joined(separator: ", ")
        }

        let masa = FerdiumMasasi(kalici: false)
        masa.hedefBul = { app }
        masa.dockAdi = nil
        masa.dockOkuyucu = { dock.oku() }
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
        // Hesap pencereciği Payda kartına bağlanır, kart gizlenince tek başına köşede kalır.
        let kartPaneli = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 300, height: 140), styleMask: [.nonactivatingPanel, .borderless],
                                 backing: .buffered, defer: false)
        kartPaneli.alphaValue = 0.02
        kartPaneli.ignoresMouseEvents = true
        kartPaneli.level = .floating
        kartPaneli.setFrameOrigin(NSPoint(x: ekran.visibleFrame.maxX - 312, y: ekran.visibleFrame.maxY - 148))
        kartPaneli.orderFrontRegardless()
        masa.kartPenceresi = { kartPaneli }
        kontrol(bekle(enCok: 3) {
            guard let p = masa.serit.pencere else { return false }
            return masa.serit.kartaBagli && abs(p.frame.width - 300) < 1 && abs(p.frame.maxY - (kartPaneli.frame.minY - 6)) < 1
                && abs(p.frame.minX - kartPaneli.frame.minX) < 1
        }, "hesap pencereciği Payda kartına bağlandı (altında, aynı genişlikte)", "\(masa.serit.pencere.map { "\($0.frame)" } ?? "-") kart=\(kartPaneli.frame)")
        kartPaneli.setFrameOrigin(NSPoint(x: kartPaneli.frame.minX - 200, y: kartPaneli.frame.minY))
        kontrol(bekle(enCok: 2) { abs((masa.serit.pencere?.frame.minX ?? 0) - kartPaneli.frame.minX) < 1 }, "kart taşınınca pencerecik de taşındı")
        kartPaneli.orderOut(nil)
        kontrol(bekle(enCok: 3) { masa.serit.gorunur && !masa.serit.kartaBagli }, "kart gizlenince pencerecik tek başına görünür kaldı")
        masa.kartPenceresi = nil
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

        // 3) Yeni ileti (nokta rozeti, sahibin Ferdium'undaki gibi). Ferdium gizli: kenar çubuğu bayat kalır, yalnız Dock
        //    rozeti değişir → masa öne gelir (etkinleştirmeden), Ferdium görünür olunca hesap kenardan bulunur.
        rozet("Sena", "•")
        kontrol(bekle(enCok: 5) { masa.hal == .calisma }, "Sena'ya yeni ileti → masa açıldı", "hal=\(masa.hal) \(masa.hesaplar)")
        kontrol(bekle(enCok: 4) { masa.sonBildirim == "Sena" }, "Ferdium görünür olunca yeni iletinin hesabı bulundu (Sena; gizliyken kenar bayattı)",
                "\(masa.sonBildirim ?? "-")")
        kontrol(bekle(enCok: 3) { (MasaAX.metin(anaPencere, kAXTitleAttribute) ?? "").contains("Sena") && masa.aktifHesap == "Sena" },
                "Ferdium bildirim gelen hesaba (Sena) kendiliğinden geçti", "başlık=\(MasaAX.metin(anaPencere, kAXTitleAttribute) ?? "-")")
        kontrol(bekle(enCok: 2) { masa.gezgin.konum?.standardizedFileURL == sena.standardizedFileURL }, "klasör de Sena'nınki",
                "\(masa.gezgin.konum?.lastPathComponent ?? "-")")
        let alan = masa.yanEkranAlani()
        let duzen = MasaDuzeni.varsayilan(alan: alan, ferdiumSagda: ekran.frame.midX < (NSScreen.screens.first?.frame.midX ?? 0) || ekran == NSScreen.screens.first)
        kontrol(bekle(enCok: 3) { !app.isHidden && yakin(MasaAX.cerceve(anaPencere), duzen.ferdium) },
                "Ferdium yan ekranda yerinde", "\(MasaAX.cerceve(anaPencere).map { "\($0)" } ?? "-") ≠ \(duzen.ferdium)")
        kontrol(bekle(enCok: 2) { !MasaAX.kucukMu(ceviriPencere) && yakin(MasaAX.cerceve(ceviriPencere), duzen.ceviri) },
                "çeviri penceresi Dock'tan döndü, yerinde", "\(MasaAX.cerceve(ceviriPencere).map { "\($0)" } ?? "-") ≠ \(duzen.ceviri)")
        kontrol(masa.klasorPaneli.gorunur && yakin(masa.klasorPaneli.axCerceve, duzen.klasor) && !masa.serit.gorunur,
                "klasör paneli yerinde, şerit gizli", "\(masa.klasorPaneli.axCerceve.map { "\($0)" } ?? "-")")
        kontrol(bizOneGectik.isEmpty, "klavye odağı yerinde kaldı (etkinleştirme yok)", bizOneGectik.joined(separator: ", "))
        if ProcessInfo.processInfo.environment["MASA_IZ"] != nil {
            print("  iz: ferdium=\(MasaAX.cerceve(anaPencere).map { "\($0)" } ?? "-") çeviri=\(MasaAX.cerceve(ceviriPencere).map { "\($0)" } ?? "-") panel=\(masa.klasorPaneli.axCerceve.map { "\($0)" } ?? "-") hal=\(masa.hal)")
            let liste = (CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]]) ?? []
            for bilgi in liste.filter({ ($0[kCGWindowLayer as String] as? Int) == 0 }).prefix(10) {
                let b = (bilgi[kCGWindowBounds as String] as? NSDictionary).flatMap { CGRect(dictionaryRepresentation: $0) } ?? .zero
                print("  iz pencere: \(bilgi[kCGWindowOwnerName as String] ?? "?") pid=\(bilgi[kCGWindowOwnerPID as String] ?? "?") katman=\(bilgi[kCGWindowLayer as String] ?? "?") alfa=\(bilgi[kCGWindowAlpha as String] ?? "?") \(b)")
            }
        }
        let acilisYuvalari = [MasaAX.cerceve(anaPencere) ?? .zero, MasaAX.cerceve(ceviriPencere) ?? .zero, masa.klasorPaneli.axCerceve ?? .zero]
        let acilistaUstte = usttekiler(acilisYuvalari)
        bekle(2.2)
        let yuvalar = [MasaAX.cerceve(anaPencere) ?? .zero, MasaAX.cerceve(ceviriPencere) ?? .zero, masa.klasorPaneli.axCerceve ?? .zero]
        let ustte = FerdiumMasasi.ustteki(yuvalar: yuvalar, ferdiumPid: pid, kendiPid: getpid(), safariPid: pid,
                                          ceviriCercevesi: MasaAX.cerceve(ceviriPencere))
        // Kullanıcının o an yan ekranda çalıştığı (öndeki uygulamanın) penceresi masanın önünde kalabilir; bu hata değildir.
        let sahipler = FerdiumMasasi.ustSahipleri(yuvalar)
        let ondekiPid = NSWorkspace.shared.frontmostApplication?.processIdentifier
        let uygun = ustte.enumerated().allSatisfy { sira, bizde in bizde || (sahipler[sira]?.pid == ondekiPid && ondekiPid != pid) }
        if uygun, ustte.contains(false) { print("  bilgi: öndeki uygulamanın yan ekrandaki penceresi bir yuvanın önünde kaldı: \(ustte)") }
        kontrol(uygun && masa.hal == .calisma,
                "Ferdium, çeviri ve klasör kendi yerlerinde en üstte; masa kendiliğinden kapanmadı",
                "en üstte bizim mi=\(ustte) hal=\(masa.hal) · \(masa.sonOlay) · açılışta üstteki: \(acilistaUstte) · şimdi: \(usttekiler(acilisYuvalari)) · öndeki: \(NSWorkspace.shared.frontmostApplication?.localizedName ?? "-")")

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
        rozet("Elena", "3")
        kontrol(bekle(enCok: 5) { masa.hal == .calisma && masa.sonBildirim == "Elena" }, "sayılı rozet (Elena 3) de masayı açar",
                "hal=\(masa.hal) \(masa.hesaplar)")
        kontrol(bekle(enCok: 3) { masa.aktifHesap == "Elena" }, "ve Elena hesabına geçti", "\(masa.aktifHesap ?? "-")")
        rozet("Sarah", "1")
        // Kenar çubuğu en geç 3 sn'de bir okunur: ileti masa açıkken görülmüş olsun.
        bekle(4)
        kontrol(masa.aktifHesap == "Elena", "masa açıkken başka hesaba gelen ileti hesabı değiştirmez", "\(masa.aktifHesap ?? "-")")
        // Bildirimle açılıp bakılmamış masa: masaya tıklamak açık tutar, dışarı tıklamak indirir (gerçek pencere listesiyle).
        func orta(_ c: CGRect?) -> CGPoint? { c.map { CGPoint(x: $0.midX, y: $0.midY) } }
        for (ad, nokta) in [("Ferdium", orta(MasaAX.cerceve(anaPencere))), ("çeviri", orta(MasaAX.cerceve(ceviriPencere))),
                            ("klasör paneli", orta(masa.klasorPaneli.axCerceve))] {
            let sonuc = nokta.flatMap { masa.disTiklama($0) }
            kontrol(sonuc == .masa && masa.hal == .calisma, "\(ad) penceresine tıklamak masayı açık tutar",
                    "hedef=\(sonuc.map { "\($0)" } ?? "-") hal=\(masa.hal)")
        }
        let anaEkran = CGRect(origin: .zero, size: NSScreen.screens.first?.frame.size ?? .zero)
        let disNokta = stride(from: anaEkran.minY + 120, to: anaEkran.maxY - 120, by: 80).lazy.flatMap { y in
            stride(from: anaEkran.minX + 120, to: anaEkran.maxX - 120, by: 80).lazy.map { CGPoint(x: $0, y: y) }
        }.first { masa.tiklamaHedefi($0) == .disari }
        let disSonuc = disNokta.flatMap { masa.disTiklama($0) }
        kontrol(disSonuc == .disari && bekle(enCok: 3) { masa.hal == .sakin && app.isHidden },
                "bakılmamış bildirim masası dışarı (ana ekrana) tıklayınca şeride indi",
                "nokta=\(disNokta.map { "\($0)" } ?? "bulunamadı") hedef=\(disSonuc.map { "\($0)" } ?? "-") hal=\(masa.hal)")
        kontrol(masa.disTiklama(disNokta ?? .zero) == nil, "masa kapalıyken tıklama yok sayılır")
        // Pencerecikte hesaba tıklama → masa o hesapla açılır
        masa.seritTiklandi(hesap: "Sena")
        kontrol(bekle(enCok: 3) { masa.hal == .calisma && masa.aktifHesap == "Sena" }, "pencerecikte Sena'ya tıklayınca masa Sena ile açıldı",
                "hal=\(masa.hal) hesap=\(masa.aktifHesap ?? "-")")
        masa.kucult()
        _ = bekle(enCok: 3) { masa.hal == .sakin && app.isHidden }

        // 6) Kapatınca her şey geri gelir
        masa.ayarlar.acik = false
        kontrol(bekle(enCok: 3) { !app.isHidden && !MasaAX.kucukMu(ceviriPencere) && !masa.serit.gorunur && !masa.klasorPaneli.gorunur },
                "masa kapatılınca Ferdium ve çeviri penceresi geri geldi, paneller kapandı")
        masa.durdur()
        gonder("cik")
        surec.waitUntilExit()
        kontrol(bizOneGectik.isEmpty, "sınama boyunca Gözcü ve Ferdium hiç öne geçmedi (klavye kullanıcıda)", bizOneGectik.joined(separator: ", "))
        print(basarisiz == 0 ? "MASA SINAMASI GEÇTİ" : "MASA SINAMASI KALDI: \(basarisiz)")
        return basarisiz == 0 ? 0 : 1
    }
}
