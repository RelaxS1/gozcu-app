import AppKit
import Combine
import GozcuCore
import SwiftUI

/// Sakin haldeki küçük şerit: yan ekranın köşesinde hesaplar ve okunmamış sayıları. Tıklayınca masa açılır.
/// Odak çalmaz, her masaüstünde görünür; tutamağından sürüklenip bırakılan yer hatırlanır.
@MainActor
final class MasaSeridi {
    private weak var masa: FerdiumMasasi?
    private var panel: NSPanel?
    private var host: NSHostingView<AnyView>?
    private var izleyici: AnyCancellable?
    private var surukleBaslangic: (fare: NSPoint, koken: NSPoint)?

    init(masa: FerdiumMasasi) {
        self.masa = masa
    }

    var gorunur: Bool { panel?.isVisible == true }
    var pencere: NSPanel? { panel }

    func goster() {
        let panel = hazirla()
        boyutla()
        konumla(sifirla: false)
        panel.alphaValue = masa?.gorunmez == true ? 0.02 : 1
        panel.orderFrontRegardless()
    }

    func gizle() { panel?.orderOut(nil) }

    /// Kayıtlı yere ya da yan ekranın sağ üst köşesine koyar.
    func konumla(sifirla: Bool) {
        guard let panel, let masa else { return }
        if sifirla { masa.ayarlar.seritKonumu = nil }
        let boyut = panel.frame.size
        if let kayitli = masa.ayarlar.seritKonumu,
           NSScreen.screens.contains(where: { $0.visibleFrame.insetBy(dx: -4, dy: -4).contains(NSRect(origin: kayitli, size: boyut)) }) {
            panel.setFrameOrigin(kayitli)
            return
        }
        guard let ekran = masa.masaEkrani else { return }
        let alan = ekran.visibleFrame
        panel.setFrameOrigin(NSPoint(x: alan.maxX - boyut.width - 12, y: alan.maxY - boyut.height - 8))
    }

    /// İçerik değişince (rozet geldi/gitti) sağ kenar sabit kalarak genişler/daralır.
    func boyutla() {
        guard let panel, let host else { return }
        let yeni = host.fittingSize
        guard abs(yeni.width - panel.frame.width) > 0.5 || abs(yeni.height - panel.frame.height) > 0.5 else { return }
        let eski = panel.frame
        panel.setFrame(NSRect(x: eski.maxX - yeni.width, y: eski.maxY - yeni.height, width: yeni.width, height: yeni.height),
                       display: true)
    }

    func surukle(bitti: Bool) {
        guard let panel else { return }
        let fare = NSEvent.mouseLocation
        if surukleBaslangic == nil { surukleBaslangic = (fare, panel.frame.origin) }
        guard let baslangic = surukleBaslangic else { return }
        panel.setFrameOrigin(NSPoint(x: baslangic.koken.x + fare.x - baslangic.fare.x, y: baslangic.koken.y + fare.y - baslangic.fare.y))
        if bitti {
            surukleBaslangic = nil
            masa?.ayarlar.seritKonumu = panel.frame.origin
        }
    }

    private func hazirla() -> NSPanel {
        if let panel { return panel }
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 220, height: 30),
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
        panel.title = "Ferdium şeridi"
        if let masa {
            let host = NSHostingView(rootView: AnyView(MasaSeridiView(masa: masa, surukle: { [weak self] in self?.surukle(bitti: $0) })
                .preferredColorScheme(.dark)))
            panel.contentView = host
            self.host = host
            izleyici = masa.objectWillChange.sink { [weak self] _ in
                DispatchQueue.main.async { MainActor.assumeIsolated { self?.boyutla() } }
            }
        }
        self.panel = panel
        return panel
    }
}
