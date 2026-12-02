import AppKit
import SwiftUI

/// Müşteri kartı (odak çalmayan yüzen panel) ve Satış/Görüşme formu, ses, hatırlatma, metin aktarma pencereleri.
@MainActor
final class PaydaPanels {
    private let bridge: PaydaBridge
    private let replies: ReadyReplies
    private var card: NSPanel?
    private var form: NSPanel?
    private var returnTo: NSRunningApplication?

    init(bridge: PaydaBridge, replies: ReadyReplies) {
        self.bridge = bridge
        self.replies = replies
        bridge.onChatChanged = { [weak self] in self?.updateCard() }
    }

    func updateCard() {
        let shouldShow = bridge.settings.showCustomerCard && bridge.isReady && bridge.currentChat != nil
        PaydaBridge.log("kart: \(shouldShow ? "göster" : "gizle") (ayar \(bridge.settings.showCustomerCard), hazır \(bridge.isReady), sohbet \(bridge.currentChat != nil))")
        guard shouldShow else { card?.orderOut(nil); return }
        if card == nil {
            let panel = CardPanel(contentRect: NSRect(x: 0, y: 0, width: 290, height: 170),
                                  styleMask: [.nonactivatingPanel, .borderless], backing: .buffered, defer: true)
            panel.isOpaque = false
            panel.backgroundColor = .clear
            panel.hasShadow = true
            panel.isFloatingPanel = true
            panel.level = .floating
            panel.hidesOnDeactivate = false
            panel.becomesKeyOnlyIfNeeded = true
            panel.isMovableByWindowBackground = true
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            let view = CustomerCardView(bridge: bridge,
                                        openForm: { [weak self] in self?.openForm($0) },
                                        openVoice: { [weak self] in self?.openVoice() },
                                        openReminder: { [weak self] in self?.openReminder() },
                                        openImport: { [weak self] in self?.openImport() },
                                        openBlock: { [weak self] in self?.openBlock($0) },
                                        onResize: { [weak self] in self?.resizeCard(to: $0) },
                                        keyboard: { [weak self] in self?.cardKeyboard($0) })
            let host = NSHostingView(rootView: view
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(.white.opacity(0.12))))
            panel.contentView = host
            card = panel
            if let screen = NSScreen.main {
                let frame = screen.visibleFrame
                panel.setFrameTopLeftPoint(NSPoint(x: frame.maxX - 306, y: frame.maxY - 16))
            }
        }
        if let host = card?.contentView { resizeCard(to: host.fittingSize) }
        card?.orderFrontRegardless()
    }

    /// İçerik büyüyüp küçüldükçe kartın SOL ÜST köşesi yerinde kalır, yani kart AŞAĞI doğru uzar (ses bölümü);
    /// ekranın altına taşacaksa kart yukarı kaydırılır.
    private func resizeCard(to size: CGSize) {
        guard let card, size.width > 0, size.height > 0 else { return }
        var frame = card.frame
        guard abs(frame.height - size.height) > 0.5 || abs(frame.width - size.width) > 0.5 else { return }
        let top = frame.maxY
        frame.size = size
        frame.origin.y = top - size.height
        if let visible = (card.screen ?? NSScreen.main)?.visibleFrame, frame.minY < visible.minY + 8 {
            frame.origin.y = min(visible.minY + 8, visible.maxY - size.height)
        }
        card.setFrame(frame, display: true)
    }

    /// Kartta ses bölümü açıldı/kapandı: yazı için kart anahtar pencere olur (uygulama öne gelmez, sohbet açık kalır);
    /// kapanınca klavye sohbet uygulamasına geri verilir.
    private func cardKeyboard(_ wanted: Bool) {
        guard let card else { return }
        if wanted {
            card.makeKey()
        } else if card.isKeyWindow {
            card.resignKey()
            NSWorkspace.shared.frontmostApplication.flatMap { $0.bundleIdentifier == Bundle.main.bundleIdentifier ? nil : $0 }?
                .activate(options: [])
        }
    }

    func openForm(_ mode: PaydaFormMode = .touch) {
        present(title: "Payda", PaydaFormView(bridge: bridge, close: { [weak self] in self?.closeForm() }, initialCam: mode == .cam))
    }

    func openVoice() {
        present(title: "Sesli mesaj", PaydaVoiceView(bridge: bridge, close: { [weak self] in self?.closeForm() }))
    }

    func openReminder() {
        present(title: "Hatırlatma", PaydaReminderView(bridge: bridge, close: { [weak self] in self?.closeForm() }))
    }

    func openBlock(_ mode: PaydaBlockMode) {
        present(title: "Payda", PaydaBlockView(bridge: bridge, mode: mode, close: { [weak self] in self?.closeForm() }))
    }

    func openImport() {
        present(title: "Hazır Yanıtlar’a ekle", PaydaSnippetImportView(bridge: bridge, replies: replies, close: { [weak self] in self?.closeForm() })
            .padding(20).frame(width: 620))
    }

    /// Etkinleşen (yazı girilebilen) tek pencere; yenisi açılınca eskisi kapanır, kapanınca sohbete dönülür.
    private func present<Content: View>(title: String, _ content: Content) {
        returnTo = NSWorkspace.shared.frontmostApplication
        form?.close()
        let panel = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 680, height: 420),
                            styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
        panel.title = title
        panel.titlebarAppearsTransparent = true
        panel.level = .floating
        panel.isReleasedWhenClosed = false
        panel.contentView = NSHostingView(rootView: content)
        panel.setContentSize(panel.contentView?.fittingSize ?? NSSize(width: 680, height: 420))
        panel.center()
        form = panel
        NSApp.activate(ignoringOtherApps: true)
        panel.makeKeyAndOrderFront(nil)
    }

    private func closeForm() {
        form?.close()
        form = nil
        if returnTo?.bundleIdentifier != Bundle.main.bundleIdentifier { returnTo?.activate(options: []) }
    }
}

/// Kenarlıksız panel normalde anahtar pencere olamaz; kartın ses bölümüne yazı yazılabilsin diye olabilir.
/// `.nonactivatingPanel` + `becomesKeyOnlyIfNeeded`: yalnız yazı kutusuna tıklanınca anahtar olur, Gözcü öne gelmez.
final class CardPanel: NSPanel {
    override var canBecomeKey: Bool { true }
}
