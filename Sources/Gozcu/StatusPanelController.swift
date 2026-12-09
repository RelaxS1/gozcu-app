import AppKit
import Combine
import GozcuCore
import SwiftUI

/// Kenarlıksız panel: uygulamayı öne getirmeden klavye odağı alabilir (arama kutusu için).
private final class WidgetPanel: NSPanel {
    var onCancel: (() -> Void)?

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    override func cancelOperation(_ sender: Any?) {
        onCancel?()
    }
}

@MainActor
final class StatusPanelController: NSObject {
    private let store: Store
    private let statusItem: NSStatusItem
    private var panelIfVisibleOnce: WidgetPanel?
    private let openTools: () -> Void
    private let onWillShow: () -> Void
    private let addToolItems: (NSMenu) -> Void
    private var outsideMonitor: Any?
    private var awakeWatch: AnyCancellable?

    init(store: Store, openTools: @escaping () -> Void, onWillShow: @escaping () -> Void, addToolItems: @escaping (NSMenu) -> Void) {
        self.store = store
        self.openTools = openTools
        self.onWillShow = onWillShow
        self.addToolItems = addToolItems
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        super.init()

        if let button = statusItem.button {
            button.image = NSImage(systemSymbolName: "binoculars.fill", accessibilityDescription: "Gözcü")
            button.image?.isTemplate = true
            button.imagePosition = .imageLeading
            button.target = self
            button.action = #selector(statusClicked)
            button.sendAction(on: [.leftMouseUp, .rightMouseUp])
        }
        updateBadge(store.newCount)
        // Sürekli açık sayfadan/menüden değişince ipucu güncellensin (@Published değişmeden önce yayar → sonraki tur).
        awakeWatch = KeepAwake.shared.objectWillChange.receive(on: DispatchQueue.main).sink { [weak self] _ in
            guard let self else { return }
            self.updateBadge(self.store.newCount)
        }
    }

    var window: NSWindow? { panelIfVisibleOnce }
    var statusFrame: NSRect? { statusItem.button?.window?.frame }

    private func loadPanel() -> WidgetPanel {
        if let panelIfVisibleOnce { return panelIfVisibleOnce }
        let panel = Self.makePanel(store: store)
        panel.onCancel = { [weak self] in
            guard let self else { return }
            if self.store.confirm != nil { self.store.confirm = nil }
            else { self.hide() }
        }
        panelIfVisibleOnce = panel
        updatePin(store.pinned)
        return panel
    }

    func updatePin(_ pinned: Bool) {
        panelIfVisibleOnce?.level = pinned ? .floating : .statusBar
    }

    func shutdown() {
        hide()
        NSStatusBar.system.removeStatusItem(statusItem)
    }

    private static func makePanel(store: Store) -> WidgetPanel {
        let rect = NSRect(x: 0, y: 0, width: Layout.width, height: Layout.height)
        let panel = WidgetPanel(contentRect: rect,
                            styleMask: [.borderless, .nonactivatingPanel, .fullSizeContentView],
                            backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.level = .statusBar
        panel.isFloatingPanel = true
        panel.hidesOnDeactivate = false
        panel.isMovableByWindowBackground = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
        panel.animationBehavior = .utilityWindow
        // Arkadaki içeriği bulanıklaştıran yarı saydam zemin (sistemin açık/koyu görünümünü izler).
        let fx = NSVisualEffectView(frame: rect)
        fx.material = .popover
        fx.blendingMode = .behindWindow
        fx.state = .active
        fx.maskImage = Self.maskImage(radius: Layout.corner)
        fx.autoresizingMask = [.width, .height]

        let host = NSHostingView(rootView: PanelChrome(store: store))
        host.frame = rect
        host.autoresizingMask = [.width, .height]
        fx.addSubview(host)
        panel.contentView = fx
        return panel
    }

    private static func maskImage(radius: CGFloat) -> NSImage {
        let d = radius * 2 + 1
        let img = NSImage(size: NSSize(width: d, height: d), flipped: false) { rect in
            NSColor.black.setFill()
            NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius).fill()
            return true
        }
        img.capInsets = NSEdgeInsets(top: radius, left: radius, bottom: radius, right: radius)
        img.resizingMode = .stretch
        return img
    }

    func updateBadge(_ n: Int) {
        guard let button = statusItem.button else { return }
        button.title = n > 0 ? " \(n)" : ""
        let base = n > 0
            ? "Gözcü — \(n) yeni sistem öğesi incelenmeyi bekliyor"
            : "Gözcü — çalışan uygulamalar ve sistem etkisi"
        let awake = KeepAwake.shared
        button.toolTip = awake.isActive ? base + "\nSürekli açık: Mac uyumuyor (\(awake.reason))" : base
    }

    @objc private func statusClicked() {
        if NSApp.currentEvent?.type == .rightMouseUp {
            let menu = NSMenu()
            menu.addItem(withTitle: panelIfVisibleOnce?.isVisible == true ? "Paneli Gizle" : "Paneli Göster",
                         action: #selector(togglePanel), keyEquivalent: "").target = self
            addToolItems(menu)
            menu.addItem(.separator())
            menu.addItem(withTitle: "Gözcü'den Çık", action: #selector(NSApplication.terminate(_:)),
                         keyEquivalent: "q")
            statusItem.menu = menu
            statusItem.button?.performClick(nil)
            statusItem.menu = nil
            return
        }
        openTools()
    }

    @objc private func togglePanel() {
        panelIfVisibleOnce?.isVisible == true ? hide() : show()
    }

    func show() {
        onWillShow()
        let panel = loadPanel()
        if !store.pinned || !panel.isVisible { positionPanel(panel) }
        panel.makeKeyAndOrderFront(nil)
        store.setVisible(true)
        if outsideMonitor == nil {
            // Dışarı tıklanınca kapan (sabitlenmişse açık kal).
            outsideMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) {
                [weak self] _ in
                guard let self, !self.store.pinned else { return }
                self.hide()
            }
        }
    }

    func hide() {
        panelIfVisibleOnce?.orderOut(nil)
        store.confirm = nil
        store.setVisible(false)
        if let m = outsideMonitor {
            NSEvent.removeMonitor(m)
            outsideMonitor = nil
        }
    }

    /// Menü çubuğu simgesinin hemen altına, ekran içinde kalacak şekilde yerleştir.
    private func positionPanel(_ panel: WidgetPanel) {
        let size = NSSize(width: Layout.width, height: Layout.height)
        guard let button = statusItem.button, let bwin = button.window,
              let screen = bwin.screen ?? NSScreen.main else {
            panel.center()
            return
        }
        let anchor = bwin.convertToScreen(button.convert(button.bounds, to: nil))
        let visible = screen.visibleFrame
        let h = min(size.height, visible.height - 12)
        var x = anchor.midX - size.width / 2
        x = min(max(x, visible.minX + 8), visible.maxX - size.width - 8)
        let y = max(visible.minY + 6, anchor.minY - h - 6)
        panel.setFrame(NSRect(x: x, y: y, width: size.width, height: h), display: true)
    }
}

/// Panelin cam kenar vurgusu + içerik.
struct PanelChrome: View {
    @ObservedObject var store: Store

    var body: some View {
        RootView(store: store)
            .overlay {
                RoundedRectangle(cornerRadius: Layout.corner, style: .continuous)
                    .strokeBorder(
                        LinearGradient(colors: [Color.white.opacity(0.28), Color.white.opacity(0.06)],
                                       startPoint: .top, endPoint: .bottom),
                        lineWidth: 1)
                    .allowsHitTesting(false)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
