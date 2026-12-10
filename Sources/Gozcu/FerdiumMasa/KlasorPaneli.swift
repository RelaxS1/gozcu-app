import AppKit
import GozcuCore
import SwiftUI

/// Masadaki klasör penceresi: Gözcü'nün odak çalmayan paneli. Tıklamak klavyeyi Ferdium'dan almaz;
/// dosya buradan sohbete sürüklenir ya da kopyalanıp ⌘V ile eklenir.
@MainActor
final class KlasorPaneli {
    private weak var masa: FerdiumMasasi?
    private var panel: NSPanel?
    private var geriTusu: Any?

    init(masa: FerdiumMasasi) {
        self.masa = masa
    }

    var gorunur: Bool { panel?.isVisible == true }
    var pencere: NSPanel? { panel }

    private var birincilYukseklik: CGFloat { NSScreen.screens.first?.frame.height ?? 0 }

    /// Panelin şu anki yeri (erişilebilirlik düzleminde).
    var axCerceve: CGRect? {
        panel.map { MasaDuzeni.cevir($0.frame, birincilYukseklik: birincilYukseklik) }
    }

    func goster(axCerceve: CGRect) {
        let panel = hazirla()
        panel.setFrame(MasaDuzeni.cevir(axCerceve, birincilYukseklik: birincilYukseklik), display: true)
        panel.alphaValue = masa?.gorunmez == true ? 0.02 : 1
        panel.ignoresMouseEvents = masa?.gorunmez == true
        panel.orderFrontRegardless()
    }

    func onegetir() {
        guard gorunur else { return }
        panel?.orderFrontRegardless()
    }

    func gizle() { panel?.orderOut(nil) }

    private func hazirla() -> NSPanel {
        if let panel { return panel }
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 640, height: 380),
                            styleMask: [.titled, .resizable, .fullSizeContentView, .nonactivatingPanel],
                            backing: .buffered, defer: false)
        panel.title = "Hesap klasörü"
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        for dugme in [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton] {
            panel.standardWindowButton(dugme)?.isHidden = true
        }
        panel.isFloatingPanel = false
        panel.level = .normal
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = true
        panel.isReleasedWhenClosed = false
        panel.collectionBehavior = [.fullScreenAuxiliary]
        panel.minSize = NSSize(width: 320, height: 220)
        panel.backgroundColor = NSColor(ToolboxStyle.canvas)
        if let masa {
            panel.contentView = NSHostingView(rootView: KlasorPaneliView(masa: masa, gezgin: masa.gezgin)
                .preferredColorScheme(.dark))
            // Farenin "geri" yan tuşu (3) panelin üstündeyken klasörde geri gider (Windows Gezgini gibi).
            geriTusu = NSEvent.addLocalMonitorForEvents(matching: .otherMouseDown) { [weak panel, weak masa] olay in
                guard olay.buttonNumber == 3, let panel, olay.window === panel else { return olay }
                MainActor.assumeIsolated { masa?.gezgin.geri() }
                return nil
            }
        }
        self.panel = panel
        return panel
    }
}
