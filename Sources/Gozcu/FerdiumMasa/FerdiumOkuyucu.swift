import AppKit
import ApplicationServices
import GozcuCore

/// Ferdium'dan YALNIZ iki şey okunur: açık hesabın adı (pencere başlığı) ve kenar çubuğundaki okunmamış rozetleri.
/// Sohbet içeriği okunmaz. Öğeler önbellekte tutulur; tur başına birkaç çağrı. Yalnız masa kuyruğundan çağrılır.
final class FerdiumOkuyucu: @unchecked Sendable {
    let pid: pid_t
    private let uygulama: AXUIElement
    private let dockAdi: String?
    private var pencere: AXUIElement?
    private var liste: AXUIElement?
    private var dockOgesi: AXUIElement?

    init(pid: pid_t, dockAdi: String?) {
        self.pid = pid
        self.dockAdi = dockAdi
        uygulama = MasaAX.uygulama(pid)
        MasaAX.electronAc(uygulama)
    }

    /// Ferdium'un ana penceresi ("Ferdium - …" başlıklı); gizliyken de önbellekteki öğe geçerli kalır.
    func anaPencere() -> AXUIElement? {
        if MasaAX.gecerli(pencere) { return pencere }
        let hepsi = MasaAX.pencereler(uygulama)
        pencere = hepsi.first { (MasaAX.metin($0, kAXTitleAttribute) ?? "").hasPrefix("Ferdium") } ?? hepsi.first
        liste = nil
        return pencere
    }

    func baslik() -> String? { anaPencere().flatMap { MasaAX.metin($0, kAXTitleAttribute) } }

    func hesapAdi() -> String? { baslik().flatMap { FerdiumKenarOkuma.hesapAdi(baslik: $0) } }

    /// Kenar çubuğundaki hesaplar ve rozetleri; liste bulunamazsa nil.
    func kenar() -> [FerdiumHesap]? {
        guard let pencere = anaPencere(), let cerceve = MasaAX.cerceve(pencere) else { return nil }
        if !MasaAX.gecerli(liste) { liste = listeBul(pencere, cerceve, 0) }
        guard let liste else { return nil }
        var metinler: [FerdiumKenarOkuma.Metin] = []
        topla(liste, 0, &metinler)
        let sonuc = FerdiumKenarOkuma.hesaplar(metinler)
        if sonuc.isEmpty { self.liste = nil }
        return sonuc.isEmpty ? nil : sonuc
    }

    /// Pencerenin sol kenarındaki dar liste (Ferdium servis listesi). Sağdaki sohbet görünümlerine inilmez.
    private func listeBul(_ oge: AXUIElement, _ pencere: CGRect, _ derinlik: Int) -> AXUIElement? {
        guard derinlik < 16 else { return nil }
        if MasaAX.metin(oge, kAXRoleAttribute) == "AXList", let f = MasaAX.cerceve(oge),
           f.minX < pencere.minX + 24, f.width < 140, f.height > 40 {
            return oge
        }
        for cocuk in MasaAX.cocuklar(oge) {
            if let nokta = MasaAX.konum(cocuk), nokta.x > pencere.minX + 88 { continue }
            if let bulunan = listeBul(cocuk, pencere, derinlik + 1) { return bulunan }
        }
        return nil
    }

    private func topla(_ oge: AXUIElement, _ derinlik: Int, _ metinler: inout [FerdiumKenarOkuma.Metin]) {
        guard derinlik < 4 else { return }
        for cocuk in MasaAX.cocuklar(oge) {
            if MasaAX.metin(cocuk, kAXRoleAttribute) == "AXStaticText" {
                let deger = MasaAX.metin(cocuk, kAXValueAttribute) ?? MasaAX.metin(cocuk, kAXTitleAttribute) ?? ""
                metinler.append(.init(deger, y: MasaAX.konum(cocuk).map { Double($0.y) }))
            } else {
                topla(cocuk, derinlik + 1, &metinler)
            }
        }
    }

    /// Ferdium'u `ad` hesabına geçirir: "Servisler" menüsündeki hesap öğesine erişilebilirlikle basılır (⌘1… ile aynı iş).
    /// Pencereye tıklanmaz, fare ve klavye kullanılmaz. Öğe bulunamazsa ya da basılamazsa false.
    func hesabaGec(_ ad: String, hesaplar: Set<String>) -> Bool {
        guard let oge = hesapOgesi(ad, hesaplar: hesaplar) else { return false }
        return AXUIElementPerformAction(oge, kAXPressAction as CFString) == .success
    }

    /// Hesabın Servisler menüsündeki öğesi (basmadan; salt okuma).
    func hesapOgesi(_ ad: String, hesaplar: Set<String>) -> AXUIElement? {
        guard let cubuk = MasaAX.deger(uygulama, kAXMenuBarAttribute), CFGetTypeID(cubuk) == AXUIElementGetTypeID() else { return nil }
        var ogeler: [[AXUIElement]] = []
        var menuler: [[(baslik: String, kisayol: String?)]] = []
        for ust in MasaAX.cocuklar(cubuk as! AXUIElement) {
            for menu in MasaAX.cocuklar(ust) {
                let liste = MasaAX.cocuklar(menu)
                ogeler.append(liste)
                menuler.append(liste.map { (MasaAX.metin($0, kAXTitleAttribute) ?? "", MasaAX.metin($0, "AXMenuItemCmdChar")) })
            }
        }
        guard let yer = FerdiumKenarOkuma.servisOgesi(menuler: menuler, ad: ad, hesaplar: hesaplar) else { return nil }
        return ogeler[yer.menu][yer.oge]
    }

    /// Dock simgesindeki rozet ("" yok, "3", "•"); Dock'ta simge yoksa nil.
    func dockRozeti() -> String? {
        guard let dockAdi else { return nil }
        if dockOgesi == nil || MasaAX.metin(dockOgesi!, kAXTitleAttribute) != dockAdi {
            dockOgesi = nil
            guard let dock = NSRunningApplication.runningApplications(withBundleIdentifier: "com.apple.dock").first else { return nil }
            let kok = MasaAX.uygulama(dock.processIdentifier, zamanAsimi: 0.3)
            arama: for liste in MasaAX.cocuklar(kok) {
                for oge in MasaAX.cocuklar(liste) where MasaAX.metin(oge, kAXTitleAttribute) == dockAdi {
                    dockOgesi = oge
                    break arama
                }
            }
        }
        guard let dockOgesi else { return nil }
        return MasaAX.metin(dockOgesi, "AXStatusLabel") ?? ""
    }
}
