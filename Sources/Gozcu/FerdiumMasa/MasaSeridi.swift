import AppKit
import Combine
import GozcuCore
import SwiftUI

/// Sakin haldeki hesap pencereciği: Ferdium'daki her hesap ve yanında okunmamış sayısı. Hesaba tıklayınca masa o hesapla
/// açılır. Payda müşteri kartı görünüyorsa onunla birleşir (kartın hemen altında, aynı genişlikte, kartla birlikte taşınır);
/// kart yoksa yan ekranın sağ üst köşesinde durur, tutamağından sürüklenip bırakılan yer hatırlanır. Odak çalmaz.
@MainActor
final class MasaSeridi {
    private weak var masa: FerdiumMasasi?
    private var panel: NSPanel?
    private var host: NSHostingView<AnyView>?
    private var izleyici: AnyCancellable?
    private var surukleBaslangic: (fare: NSPoint, koken: NSPoint)?
    private weak var bagliKart: NSWindow?
    private var kartGozcusu: [NSObjectProtocol] = []
    let bicim = SeritBicimi()
    static let genislik: CGFloat = 290

    init(masa: FerdiumMasasi) {
        self.masa = masa
    }

    var gorunur: Bool { panel?.isVisible == true }
    var pencere: NSPanel? { panel }
    /// Payda kartına bağlı mı.
    var kartaBagli: Bool { bagliKart != nil }

    /// Gösterir ya da (zaten görünürse) yalnız yerini tazeler; masa turunda her yarım saniyede çağrılabilir.
    func goster() {
        let panel = hazirla()
        panel.alphaValue = masa?.gorunmez == true ? 0.02 : 1
        panel.ignoresMouseEvents = masa?.gorunmez == true
        yerlestir()
        if !panel.isVisible { panel.orderFrontRegardless() }
    }

    func gizle() {
        kartiBirak()
        panel?.orderOut(nil)
    }

    /// Kayıtlı yer unutulur; pencerecik varsayılan yerine (karta ya da köşeye) döner.
    func konumla(sifirla: Bool) {
        if sifirla { masa?.ayarlar.seritKonumu = nil }
        yerlestir()
    }

    func yerlestir() {
        guard let panel, let masa else { return }
        if let kart = masa.kartPenceresi?(), kart.isVisible, kart !== panel {
            if bagliKart !== kart { kartiBirak(); bagla(kart) }
            let boyut = olcu(genislik: kart.frame.width, bagli: true)
            let alan = (kart.screen ?? NSScreen.main)?.visibleFrame ?? kart.frame
            ayarla(NSRect(origin: MasaDuzeni.kartaBagliKoken(kart: kart.frame, alan: alan, boyut: boyut), size: boyut))
            return
        }
        kartiBirak()
        let boyut = olcu(genislik: Self.genislik, bagli: false)
        // Kayıt sol üst köşedir: içerik uzayıp kısalınca üst kenar yerinde kalır.
        if let solUst = masa.ayarlar.seritKonumu {
            let cerceve = NSRect(x: solUst.x, y: solUst.y - boyut.height, width: boyut.width, height: boyut.height)
            if NSScreen.screens.contains(where: { $0.visibleFrame.insetBy(dx: -4, dy: -4).contains(cerceve) }) {
                ayarla(cerceve)
                return
            }
        }
        guard let ekran = masa.masaEkrani else { return }
        ayarla(NSRect(origin: MasaDuzeni.koseKokeni(alan: ekran.visibleFrame, boyut: boyut), size: boyut))
        _ = panel
    }

    func surukle(bitti: Bool) {
        guard let panel, bagliKart == nil else { return }
        let fare = NSEvent.mouseLocation
        if surukleBaslangic == nil { surukleBaslangic = (fare, panel.frame.origin) }
        guard let baslangic = surukleBaslangic else { return }
        panel.setFrameOrigin(NSPoint(x: baslangic.koken.x + fare.x - baslangic.fare.x, y: baslangic.koken.y + fare.y - baslangic.fare.y))
        if bitti {
            surukleBaslangic = nil
            masa?.ayarlar.seritKonumu = NSPoint(x: panel.frame.minX, y: panel.frame.maxY)
        }
    }

    // MARK: - İç

    private func olcu(genislik: CGFloat, bagli: Bool) -> NSSize {
        if bicim.genislik != genislik { bicim.genislik = genislik }
        if bicim.bagli != bagli { bicim.bagli = bagli }
        guard let host else { return NSSize(width: genislik, height: 90) }
        host.layoutSubtreeIfNeeded()
        let olcu = host.fittingSize
        return NSSize(width: genislik, height: max(40, olcu.height))
    }

    private func ayarla(_ cerceve: NSRect) {
        guard let panel, cerceve.integral != panel.frame.integral else { return }
        panel.setFrame(cerceve.integral, display: true)
    }

    private func bagla(_ kart: NSWindow) {
        guard let panel else { return }
        kart.addChildWindow(panel, ordered: .above)
        bagliKart = kart
        for ad in [NSWindow.didResizeNotification, NSWindow.didMoveNotification] {
            kartGozcusu.append(NotificationCenter.default.addObserver(forName: ad, object: kart, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.yerlestir() }
            })
        }
    }

    private func kartiBirak() {
        kartGozcusu.forEach(NotificationCenter.default.removeObserver)
        kartGozcusu = []
        if let bagliKart, let panel { bagliKart.removeChildWindow(panel) }
        bagliKart = nil
    }

    private func hazirla() -> NSPanel {
        if let panel { return panel }
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: Self.genislik, height: 90),
                            styleMask: [.nonactivatingPanel, .borderless], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.isFloatingPanel = true
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = true
        panel.isReleasedWhenClosed = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        panel.title = "Ferdium hesapları"
        if let masa {
            let host = NSHostingView(rootView: AnyView(MasaSeridiView(masa: masa, bicim: bicim,
                                                                      surukle: { [weak self] in self?.surukle(bitti: $0) })
                .preferredColorScheme(.dark)))
            panel.contentView = host
            self.host = host
            izleyici = masa.objectWillChange.sink { [weak self] _ in
                DispatchQueue.main.async { MainActor.assumeIsolated { if self?.gorunur == true { self?.yerlestir() } } }
            }
        }
        self.panel = panel
        return panel
    }
}
