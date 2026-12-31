import AppKit
import SwiftUI
import EkranCeviriKit
import GozcuCore
import OtoTiklayiciKit
import VideoKirpiciKit

/// Owns one hub window; embedded tools retain their original engines and settings.
@MainActor
final class ToolHub: NSObject, ObservableObject, NSWindowDelegate {
    @Published var section: HubSection = .home {
        didSet {
            if oldValue == .video, section != .video { videoIfLoaded?.pause() }
            if section == .tasks { store.showNetwork = false }
            updateVisibility()
        }
    }
    @Published var translationError = ""
    let store: Store
    let productivity: Productivity
    let access: AccessController
    let replies = ReadyReplies()
    let samibot = SamiBotController()
    let payda = PaydaBridge()
    let complaints = ComplaintTrackerStore()
    private(set) lazy var paydaPanels = PaydaPanels(bridge: payda, replies: replies)
    private lazy var paydaList = PaydaListOverlay(bridge: payda)
    @Published var replySelection: ReadyReply.ID?
    let repeater = RepeaterController()
    let permissions: GozcuPermissions
    private lazy var inputMonitor: ToolInputMonitor = {
        let monitor = ToolInputMonitor(replies: replies, repeater: repeater)
        // Tap geri çağrısını bloklamamak için düzeltmeyi bir sonraki tura al.
        monitor.onSentenceFix = { DispatchQueue.main.async { SentenceSelectionFixer.run() } }
        monitor.observer = { [weak self] type, event in self?.payda.observe(type, event: event) }
        monitor.onLauncher = { [weak self] in DispatchQueue.main.async { self?.productivity.activateFromShortcut() } }
        return monitor
    }()
    private var translationIfLoaded: EkranCeviriController?
    private var translation: EkranCeviriController {
        if let controller = translationIfLoaded { return controller }
        let controller = EkranCeviriController()
        translationIfLoaded = controller
        return controller
    }
    private var videoIfLoaded: VideoKirpiciSession?
    private var window: NSWindow?
    var onWillPresent: (() -> Void)?

    init(store: Store, productivity: Productivity, access: AccessController, permissions: GozcuPermissions) {
        self.store = store
        self.productivity = productivity
        self.access = access
        self.permissions = permissions
    }

    func start() {
        repeater.start(hostAccessibility: false)
        replies.onExpanded = { [weak self] title, content in self?.payda.recordReply(title: title, content: content) }
        _ = paydaPanels
        payda.onSnippetsChanged = { [weak self] snippets in self?.replies.syncPayda(snippets) }
        payda.start()
        paydaList.start()
        permissions.onAccessibilityRefresh = { [weak self] granted in
            guard let self else { return }
            inputMonitor.update(accessibilityGranted: granted)
            repeater.updateHostAccessibility(granted)
            permissions.setInputConnected(inputMonitor.isRunning)
        }
        permissions.start()
    }

    var video: VideoKirpiciSession {
        if let session = videoIfLoaded { return session }
        let session = VideoKirpiciSession.shared
        videoIfLoaded = session
        return session
    }

    func newReply() {
        show(.replies)
        replySelection = replies.add()
    }

    var isEditingReplies: Bool {
        section == .replies && window?.isKeyWindow == true
    }

    var visibleWindow: NSWindow? {
        window?.isVisible == true ? window : nil
    }

    func show(_ destination: HubSection = .home) {
        productivity.rememberFrontmostApplication()
        onWillPresent?()
        productivity.dismiss(restoreFocus: false)
        section = destination
        if window == nil {
            let layout = ToolboxStyle.layout
            let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: layout.windowWidth, height: layout.windowHeight),
                                  styleMask: [.titled, .closable, .resizable, .fullSizeContentView],
                                  backing: .buffered, defer: false)
            window.title = "Gözcü"
            window.titlebarAppearsTransparent = true
            window.titleVisibility = .hidden
            window.isMovableByWindowBackground = false
            window.setFrameAutosaveName("GozcuAraclar")
            window.minSize = NSSize(width: layout.minimumWidth, height: layout.minimumHeight)
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.contentView = NSHostingView(rootView: ToolHubView(hub: self))
            if let preferred = UserDefaults.standard.object(forKey: "araclarEkranKimligi") as? NSNumber,
               let screen = NSScreen.screens.first(where: {
                   ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber) == preferred
               }) {
                window.setFrameOrigin(NSPoint(x: screen.visibleFrame.midX - window.frame.width / 2,
                                              y: screen.visibleFrame.midY - window.frame.height / 2))
            } else { window.center() }
            self.window = window
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        if destination == .video { video.resume() }
        updateVisibility()
    }

    func openVideos(_ urls: [URL]) {
        show(.video)
        video.open(urls: urls)
    }

    func startTranslation(typed: Bool = false) {
        if !typed {
            permissions.refresh()
            guard permissions.screenRecordingGranted else { show(.permissions); return }
        }
        guard prepareTranslation() else { return }
        // The capture excludes this process; hide the hub to expose the target app.
        window?.orderOut(nil)
        updateVisibility()
        productivity.activatePreviousApplication { [weak self] activated in
            guard let self else { return }
            if typed, !activated {
                self.translationError = "Önce metnin bulunduğu uygulamayı seçip ⌘ Boşluk → Araçlar üzerinden geri gel."
                self.show(.translation)
                return
            }
            if typed { self.translation.translateTypedText() } else { self.translation.selectRegion() }
        }
    }

    func showTranslationSettings() {
        guard prepareTranslation() else { return }
        translation.makeSettingsMenu().popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
    }

    func closeTranslation() { translationIfLoaded?.closeOverlay() }

    private func prepareTranslation() -> Bool {
        do {
            try translation.start(
                canUseAccessibility: { [weak permissions] in permissions?.accessibilityGranted ?? false },
                canRecordScreen: { [weak self] in
                    guard let self else { return false }
                    permissions.refreshScreenRecording()
                    if permissions.screenRecordingGranted { return true }
                    DispatchQueue.main.async { [weak self] in self?.show(.permissions) }
                    return false
                }
            )
            translationError = ""
            return true
        } catch {
            translationError = error.localizedDescription
            return false
        }
    }

    private func updateVisibility() {
        store.setVisible(window?.isVisible == true && section == .tasks, owner: "hub")
    }

    func windowWillClose(_ notification: Notification) {
        store.setVisible(false, owner: "hub")
        videoIfLoaded?.pause()
    }

    /// Kullanıcı Gözcü'de bir işin ortasında mı? Sessiz güncelleme bunu bekler.
    var isBusy: Bool {
        if NSApp.keyWindow != nil || visibleWindow != nil || paydaPanels.isFormOpen || payda.busy { return true }
        if repeater.isRepeating || samibot.busy || access.busy { return true }
        if let video = videoIfLoaded, video.isBusy || video.isExporting { return true }
        // Ekranda duran çeviri (EkranCeviriKit pencereleri).
        return NSApp.windows.contains { $0.isVisible && ["Baloncuk", "SecimPenceresi", "YakalaPanel"].contains(String(describing: type(of: $0))) }
    }

    func shutdown() {
        permissions.stop()
        inputMonitor.stop()
        repeater.shutdown()
        translationIfLoaded?.stop()
        videoIfLoaded?.shutdown()
        access.stopMonitoring()
        payda.stop()
        paydaList.stop()
    }
}
