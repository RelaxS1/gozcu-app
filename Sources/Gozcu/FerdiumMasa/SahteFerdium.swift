import AppKit

/// `Gozcu --sahte-ferdium`: Ferdium Masası sınaması için sahte uygulama (yalnız sınamada).
/// Ferdium gibi "Ferdium - <hesap> - WhatsApp" başlıklı bir pencere ve solda erişilebilirlikte liste olarak görünen
/// hesap adları + rozetler; ayrıca "Supertext" başlıklı ikinci pencere (çeviri penceresi yerine).
/// Pencereler neredeyse saydamdır (ekranda görünmez). Komutlar stdin'den: `baslik <metin>`, `rozet <ad> <değer|->`, `cik`.
/// Gerçek Ferdium gibi: uygulama GİZLİYKEN kenar çubuğu erişilebilirlikte güncellenmez; rozet değişiklikleri uygulama
/// yeniden görünür olunca yansır.
@MainActor
enum SahteFerdium {
    private static var etiketler: [String: NSTextField] = [:]
    private static var rozetler: [String: NSTextField] = [:]
    private static var liste: SahteListe?
    private static var pencere: NSWindow?
    private static let adlar = ["Elena", "Sarah", "Sena"]
    private static var servisler: SahteServisler?
    private static var bekleyenRozetler: [(String, String)] = []

    static func calistir() -> Never {
        let uygulama = NSApplication.shared
        // Gerçek Ferdium gibi normal uygulama: yalnız böyle başka süreçten gizlenebilir (aksesuar uygulama gizlenmez).
        uygulama.setActivationPolicy(.regular)
        // Normal uygulamada pencereler ancak uygulama açılışını bitirince ekrana çıkar.
        DispatchQueue.main.async { MainActor.assumeIsolated { pencereleriKur() } }
        uygulama.run()
        exit(0)
    }

    private static func pencereleriKur() {
        // Ana ekranda tam ekran bir uygulama açıksa yeni pencereler görünmeyen masaüstüne düşer; yan ekranın
        // (varsa) etkin masaüstünde açılır.
        let ekran = NSScreen.screens.count > 1 ? NSScreen.screens[1] : NSScreen.screens[0]
        let o = ekran.visibleFrame.origin
        let ana = NSWindow(contentRect: NSRect(x: o.x + 60, y: o.y + 60, width: 640, height: 480), styleMask: [.titled, .resizable, .miniaturizable],
                           backing: .buffered, defer: false)
        ana.title = "Ferdium - Elena - WhatsApp"
        ana.alphaValue = 0.02
        // Görünmez pencere kullanıcının tıklamalarını yutmasın (sınama sırasında yan ekranda çalışılabilir).
        ana.ignoresMouseEvents = true
        ana.isReleasedWhenClosed = false
        let icerik = SahteKap(frame: NSRect(x: 0, y: 0, width: 640, height: 480))
        let liste = SahteListe(frame: NSRect(x: 6, y: 30, width: 68, height: 400))
        icerik.addSubview(liste)
        for (sira, ad) in adlar.enumerated() {
            let etiket = NSTextField(labelWithString: ad)
            etiket.frame = NSRect(x: 10, y: 50 + CGFloat(sira) * 73, width: 50, height: 16)
            liste.addSubview(etiket)
            etiketler[ad] = etiket
        }
        ana.contentView = icerik
        servisler = SahteServisler(adlar: adlar) { ad in
            pencere?.title = "Ferdium - \(ad) - WhatsApp"
            print("gecis \(ad) etkin=\(NSApplication.shared.isActive)")
            fflush(stdout)
        }
        ana.setFrameOrigin(NSPoint(x: o.x + 60, y: o.y + 60))
        ana.orderFrontRegardless()
        pencere = ana
        self.liste = liste
        let ceviri = NSWindow(contentRect: NSRect(x: o.x + 100, y: o.y + 80, width: 500, height: 360), styleMask: [.titled, .resizable, .miniaturizable],
                              backing: .buffered, defer: false)
        ceviri.title = "Workspace · Supertext"
        ceviri.alphaValue = 0.02
        ceviri.ignoresMouseEvents = true
        ceviri.isReleasedWhenClosed = false
        ceviri.setFrameOrigin(NSPoint(x: o.x + 100, y: o.y + 80))
        ceviri.orderFrontRegardless()
        liste.yenile()
        if ProcessInfo.processInfo.environment["SAHTE_IZ"] != nil {
            print("iz ekranlar=\(NSScreen.screens.count) çerçeve=\(ana.frame) görünür=\(ana.isVisible) alan=\(ana.isOnActiveSpace) no=\(ana.windowNumber) ekran=\(ana.screen?.localizedName ?? "-")")
        }
        NotificationCenter.default.addObserver(forName: NSApplication.didUnhideNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated {
                let bekleyen = bekleyenRozetler
                bekleyenRozetler = []
                for (ad, deger) in bekleyen { rozetKoy(ad, deger) }
            }
        }
        print("hazir \(getpid())")
        fflush(stdout)
        Thread.detachNewThread {
            while let satir = readLine() {
                DispatchQueue.main.async { MainActor.assumeIsolated { komut(satir) } }
            }
            DispatchQueue.main.async { exit(0) }
        }
    }

    private static func komut(_ satir: String) {
        let parcalar = satir.split(separator: " ", maxSplits: 2).map(String.init)
        switch parcalar.first {
        case "baslik":
            pencere?.title = parcalar.dropFirst().joined(separator: " ")
        case "rozet" where parcalar.count == 3:
            if NSApplication.shared.isHidden {
                bekleyenRozetler.append((parcalar[1], parcalar[2]))
            } else {
                rozetKoy(parcalar[1], parcalar[2])
            }
        case "cik":
            exit(0)
        default:
            break
        }
        print("tamam \(satir)")
        fflush(stdout)
    }

    private static func rozetKoy(_ ad: String, _ deger: String) {
        rozetler[ad]?.removeFromSuperview()
        rozetler[ad] = nil
        if deger != "-", let etiket = etiketler[ad], let liste {
            let rozet = NSTextField(labelWithString: deger)
            // Rozet simgenin sağ üstünde: adın 36 nokta yukarısında (Ferdium'daki gibi).
            rozet.frame = NSRect(x: 44, y: etiket.frame.minY - 36, width: 20, height: 14)
            liste.addSubview(rozet)
            rozetler[ad] = rozet
        }
        liste?.yenile()
    }
}
