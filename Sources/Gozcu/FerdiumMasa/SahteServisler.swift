import AppKit

/// Sahte Ferdium'un menüsü (yalnız sınamada): gerçek Ferdium'daki gibi "Servisler" altında her hesap ⌘1, ⌘2…;
/// ayrıca aynı menüde kısayollu başka bir öğe. Hesap seçilince `sec` çağrılır.
@MainActor
final class SahteServisler: NSObject {
    private let sec: (String) -> Void

    init(adlar: [String], sec: @escaping (String) -> Void) {
        self.sec = sec
        super.init()
        let ana = NSMenu()
        let uygulama = NSMenuItem()
        uygulama.submenu = NSMenu(title: "Ferdium")
        ana.addItem(uygulama)
        let servisOgesi = NSMenuItem(title: "Servisler", action: nil, keyEquivalent: "")
        let servisler = NSMenu(title: "Servisler")
        servisler.addItem(NSMenuItem(title: "Bildirimleri ve sesli uyarıları kapat", action: nil, keyEquivalent: "m"))
        for (sira, ad) in adlar.enumerated() {
            let oge = NSMenuItem(title: ad, action: #selector(secildi(_:)), keyEquivalent: "\(sira + 1)")
            oge.target = self
            servisler.addItem(oge)
        }
        servisOgesi.submenu = servisler
        ana.addItem(servisOgesi)
        NSApplication.shared.mainMenu = ana
    }

    @objc private func secildi(_ oge: NSMenuItem) { sec(oge.title) }
}
