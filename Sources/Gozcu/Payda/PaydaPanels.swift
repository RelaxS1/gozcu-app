import AppKit
import Combine
import GozcuCore
import SwiftUI

/// Müşteri kartı (odak çalmayan yüzen panel) ve Satış/Görüşme formu, ses, hatırlatma, metin aktarma pencereleri.
@MainActor
final class PaydaPanels {
    private let bridge: PaydaBridge
    private let replies: ReadyReplies
    private var card: NSPanel?
    private var form: NSPanel?
    private var returnTo: NSRunningApplication?
    /// × ile gizlenen sohbet: aynı sohbette kart gizli kalır, başka sohbet açılınca yine görünür.
    private var hiddenFor: String?
    private var positioning = false
    private var dragStart: (mouse: NSPoint, origin: NSPoint)?
    private var moveSettle: Timer?
    private var moveObserver: NSObjectProtocol?
    private var screenObserver: NSObjectProtocol?
    private var settingsWatch: AnyCancellable?
    private var placementWatch: AnyCancellable?
    /// Görünen müşteri kartı: Ferdium Masası'nın hesap pencereciği sakin halde buna bağlanır.
    private(set) static weak var etkinKart: NSPanel?

    init(bridge: PaydaBridge, replies: ReadyReplies) {
        self.bridge = bridge
        self.replies = replies
        bridge.onChatChanged = { [weak self] in self?.updateCard() }
        // Ayardan "kartı göster" açılıp kapanınca hemen uygula (açılınca elle gizleme de kalkar).
        settingsWatch = bridge.$settings.map(\.showCustomerCard).removeDuplicates().dropFirst()
            .sink { [weak self] on in MainActor.assumeIsolated { if on { self?.hiddenFor = nil }; self?.updateCard() } }
        // "Sağ üst köşeye al" (kayıt silinince) ya da başka yerden değişince kart hemen yerine geçer.
        placementWatch = bridge.$settings.map(\.cardPlacement).removeDuplicates().dropFirst()
            .sink { [weak self] _ in DispatchQueue.main.async { MainActor.assumeIsolated { self?.placeCard() } } }
    }

    func updateCard() {
        let chat = bridge.currentChat
        // Elle gizleme yalnız o sohbet içindir: başka sohbete geçilince kalkar.
        if let hiddenFor, let chat, chat.conversationKey != hiddenFor { self.hiddenFor = nil }
        let hidden = chat != nil && chat?.conversationKey == hiddenFor
        let shouldShow = bridge.settings.showCustomerCard && bridge.isReady && chat != nil && !hidden
        PaydaBridge.log("kart: \(shouldShow ? "göster" : "gizle") (ayar \(bridge.settings.showCustomerCard), hazır \(bridge.isReady), sohbet \(chat != nil), elle gizli \(hidden))")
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
                                        keyboard: { [weak self] in self?.cardKeyboard($0) },
                                        hide: { [weak self] in self?.hideCard() },
                                        drag: { [weak self] in self?.dragCard(ended: $0) })
            let host = NSHostingView(rootView: view
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(.white.opacity(0.12))))
            panel.contentView = host
            card = panel
            Self.etkinKart = panel
            // Kart zemininden sürüklenince de yeri kaydedilir (bırakınca).
            moveObserver = NotificationCenter.default.addObserver(forName: NSWindow.didMoveNotification, object: panel, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.cardMoved() }
            }
            screenObserver = NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.placeCard() }
            }
        }
        if testInvisible { card?.alphaValue = 0 }
        if let host = card?.contentView { resizeCard(to: host.fittingSize, force: true) }
        card?.orderFrontRegardless()
    }

    /// Kartın üstündeki ×: bu sohbet için gizlenir; başka bir sohbet açılınca kart yine görünür.
    func hideCard() {
        hiddenFor = bridge.currentChat?.conversationKey
        updateCard()
    }

    /// Menüden / ayardan "kartı göster": elle gizleme kalkar.
    func showCard() {
        hiddenFor = nil
        if !bridge.settings.showCustomerCard { bridge.settings.showCustomerCard = true }
        updateCard()
    }

    /// Kart her zaman kayıtlı köşesine göre yerleşir: boyu değişince bağlı köşe yerinde kalır (üstte aşağı, altta yukarı
    /// uzar), ekran dışına taşmaz, kart "yer değiştirip durmaz".
    private func resizeCard(to size: CGSize, force: Bool = false) {
        guard let card, size.width > 0, size.height > 0 else { return }
        guard force || abs(card.frame.height - size.height) > 0.5 || abs(card.frame.width - size.width) > 0.5 else { return }
        placeCard(size: size)
    }

    private func placeCard(size: CGSize? = nil) {
        guard let card, dragStart == nil else { return }
        let size = size ?? card.frame.size
        let placement = bridge.settings.cardPlacement ?? .standard
        let screen = Self.screen(named: placement.screen)
        let area = screen.visibleFrame
        let origin = placement.origin(cardWidth: size.width, cardHeight: size.height, areaWidth: area.width, areaHeight: area.height)
        let frame = NSRect(x: area.minX + origin.x, y: area.maxY - origin.y - size.height, width: size.width, height: size.height)
        guard frame != card.frame else { return }
        positioning = true
        card.setFrame(frame, display: true)
        positioning = false
    }

    /// Kartın üstündeki tutamaktan sürükleme (zeminden sürükleme sistemce yapılır, `cardMoved` yakalar).
    private func dragCard(ended: Bool) {
        guard let card else { return }
        let mouse = NSEvent.mouseLocation
        if ended {
            dragStart = nil
            savePlacement()
            return
        }
        if dragStart == nil { dragStart = (mouse, card.frame.origin) }
        guard let start = dragStart else { return }
        positioning = true
        card.setFrameOrigin(NSPoint(x: start.origin.x + mouse.x - start.mouse.x, y: start.origin.y + mouse.y - start.mouse.y))
        positioning = false
    }

    /// Kart zeminden sürüklendi: fare bırakılınca yeni yer kaydedilir.
    private func cardMoved() {
        guard !positioning, dragStart == nil else { return }
        moveSettle?.invalidate()
        moveSettle = Timer.scheduledTimer(withTimeInterval: 0.25, repeats: false) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else { return }
                if NSEvent.pressedMouseButtons & 1 != 0 { self.cardMoved(); return }
                self.savePlacement()
            }
        }
    }

    /// Bırakılan yer: kartın ortasının düştüğü ekranda en yakın köşeye bağlanır; kenara yakınsa kenara oturur.
    private func savePlacement() {
        guard let card else { return }
        let frame = card.frame
        let center = NSPoint(x: frame.midX, y: frame.midY)
        let screen = NSScreen.screens.first { $0.frame.contains(center) } ?? card.screen ?? Self.screen(named: nil)
        let area = screen.visibleFrame
        let placement = CardPlacement.dropped(left: frame.minX - area.minX, top: area.maxY - frame.maxY,
                                              right: area.maxX - frame.maxX, bottom: frame.minY - area.minY,
                                              screen: Self.key(for: screen))
        if bridge.settings.cardPlacement != placement { bridge.settings.cardPlacement = placement }
        PaydaBridge.log("kart yeri: \(placement.corner.rawValue) \(Int(placement.dx))×\(Int(placement.dy))")
        placeCard()
    }

    /// Ekran adı + konumu (aynı model iki ekranı ayırır). Bulunamazsa menü çubuğunun olduğu ana ekran.
    static func key(for screen: NSScreen) -> String {
        "\(screen.localizedName)@\(Int(screen.frame.minX)),\(Int(screen.frame.minY))"
    }

    static func screen(named key: String?) -> NSScreen {
        if let key, let match = NSScreen.screens.first(where: { Self.key(for: $0) == key }) { return match }
        if let key, let name = key.split(separator: "@").first,
           let match = NSScreen.screens.first(where: { $0.localizedName == name }) { return match }
        return NSScreen.screens.first ?? NSScreen.main!
    }

    // MARK: - Sınama (yalnız `--kart-yeri-sinama`; gerçek panel, ekranda görünmez)

    var testInvisible = false
    var testCardFrame: NSRect? { card?.isVisible == true ? card?.frame : nil }
    func testResize(height: CGFloat) {
        guard let card else { return }
        resizeCard(to: CGSize(width: card.frame.width, height: height))
    }
    func testDrop(origin: NSPoint) {
        card?.setFrameOrigin(origin)
        savePlacement()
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
        present(title: "Payda", PaydaFormView(bridge: bridge, close: { [weak self] in self?.closeForm() }, initialWant: mode == .cam ? "goruntulu" : mode == .meet ? "bulusma" : nil))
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
