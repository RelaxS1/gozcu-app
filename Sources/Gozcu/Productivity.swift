import AppKit
import SwiftUI
import GozcuCore

final class Productivity: NSObject, ObservableObject, NSWindowDelegate {
    @Published var query = "" { didSet { search() } }
    @Published private(set) var results: [URL] = []
    @Published private(set) var selectedIndex = 0
    @Published var message = ""
    @Published private(set) var focusRequest = 0
    var onHub: ((HubSection) -> Void)?
    var onWillPresent: (() -> Void)?
    private let permissions: GozcuPermissions
    private let searchEngine = LauncherSearchEngine()
    private var panel: LauncherPanel?
    private var previousApp: NSRunningApplication?
    private var resignObserver: NSObjectProtocol?
    private var shortcutPending = false
    private var presentedAt = Date.distantPast
    private var lastShortcut = Date.distantPast

    static let panelWidth: CGFloat = 800
    let windowHeight: CGFloat = 520
    var revealsResults: Bool { query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased().hasPrefix("find ") }
    var searchHint: String {
        if revealsResults { return "Finder’da göster · ↑ ↓ seç · Enter göster" }
        if query.hasPrefix(" ") || query.hasPrefix("open ") { return "Dosyalar · ↑ ↓ seç · Enter aç · ⌘ Enter Finder’da göster" }
        return "Dosya aramak için Boşluk ile başla veya open yaz."
    }

    init(permissions: GozcuPermissions) {
        self.permissions = permissions
        super.init()
        resignObserver = NotificationCenter.default.addObserver(forName: NSApplication.didResignActiveNotification,
                                                               object: NSApp, queue: .main) { [weak self] _ in
            guard let self, Date().timeIntervalSince(self.presentedAt) > 3 else { return }
            self.dismiss(restoreFocus: false)
        }
    }

    func activateFromShortcut() {
        guard !shortcutPending, Date().timeIntervalSince(lastShortcut) > 0.18 else { return }
        lastShortcut = Date()
        shortcutPending = true
        let deadline = Date().addingTimeInterval(0.35)
        func activateWhenReleased() {
            let modifiers = NSEvent.modifierFlags.intersection([.command, .control, .option])
            if !modifiers.isEmpty, Date() < deadline {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.015) { activateWhenReleased() }
                return
            }
            self.shortcutPending = false
            if self.panel?.isVisible == true, self.panel?.isKeyWindow == true, NSApp.isActive {
                self.dismiss()
            } else { self.show() }
        }
        activateWhenReleased()
    }

    func show() {
        let wasFocused = panel?.isVisible == true && panel?.isKeyWindow == true && NSApp.isActive
        if let front = NSWorkspace.shared.frontmostApplication, front.processIdentifier != getpid() { previousApp = front }
        onWillPresent?()
        if panel == nil { buildPanel() }
        if !wasFocused {
            query = ""
            message = ""
            positionPanel()
        }
        presentedAt = Date()
        NSApp.activate(ignoringOtherApps: true)
        panel?.makeKeyAndOrderFront(nil)
        focusRequest += 1
        search()
    }

    func rememberFrontmostApplication() {
        if let front = NSWorkspace.shared.frontmostApplication, front.processIdentifier != getpid() { previousApp = front }
    }

    func activatePreviousApplication(completion: @escaping (Bool) -> Void) {
        guard let app = previousApp, !app.isTerminated else { completion(false); return }
        app.activate(options: [])
        let deadline = Date().addingTimeInterval(0.8)
        func waitForActivation() {
            if NSWorkspace.shared.frontmostApplication?.processIdentifier == app.processIdentifier {
                completion(true)
            } else if Date() < deadline {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.03) { waitForActivation() }
            } else { completion(false) }
        }
        waitForActivation()
    }

    func showHub(_ section: HubSection) { dismiss(restoreFocus: false); onHub?(section) }

    private func buildPanel() {
        let rect = NSRect(x: 0, y: 0, width: Productivity.panelWidth, height: windowHeight)
        let window = LauncherPanel(contentRect: rect, styleMask: [.borderless], backing: .buffered, defer: false)
        window.title = "Gözcü Araması"
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.onCancel = { [weak self] in self?.dismiss() }
        window.onNumber = { [weak self] in self?.openNumber($0) }
        window.onReveal = { [weak self] in self?.openSelected(reveal: true) }
        window.level = .floating
        window.isFloatingPanel = true
        window.becomesKeyOnlyIfNeeded = false
        window.hidesOnDeactivate = false
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = true
        window.isMovableByWindowBackground = true
        window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
        let background = NSVisualEffectView(frame: rect)
        background.material = .popover
        background.blendingMode = .behindWindow
        background.state = .active
        background.wantsLayer = true
        background.layer?.cornerRadius = 18
        background.layer?.masksToBounds = true
        background.autoresizingMask = [.width, .height]
        let host = NSHostingView(rootView: ProductivityView(model: self))
        host.frame = rect
        host.autoresizingMask = [.width, .height]
        background.addSubview(host)
        window.contentView = background
        panel = window
    }

    private func positionPanel() {
        guard let panel, let screen = NSScreen.screens.first(where: { $0.frame.contains(NSEvent.mouseLocation) }) ?? NSScreen.main else { return }
        let frame = screen.visibleFrame
        panel.setFrameOrigin(NSPoint(x: frame.midX - panel.frame.width / 2, y: frame.midY - panel.frame.height / 2 + 60))
    }

    func dismiss(restoreFocus: Bool = true) {
        let wasVisible = panel?.isVisible == true
        panel?.orderOut(nil)
        searchEngine.stop()
        if wasVisible, restoreFocus, NSApp.isActive { previousApp?.activate(options: []) }
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool { dismiss(); return false }

    private func search() {
        selectedIndex = 0
        searchEngine.search(query) { [weak self] urls in
            guard let self else { return }
            let selected = self.results.indices.contains(self.selectedIndex) ? self.results[self.selectedIndex] : nil
            self.results = urls
            self.selectedIndex = selected.flatMap { urls.firstIndex(of: $0) } ?? 0
        }
    }
    func moveSelection(_ delta: Int) { selectedIndex = min(max(0, selectedIndex + delta), max(0, results.count - 1)) }
    func openSelected(reveal: Bool = false) {
        guard results.indices.contains(selectedIndex) else { return }
        open(results[selectedIndex], reveal: reveal)
    }
    func openNumber(_ index: Int) {
        guard results.indices.contains(index) else { return }
        open(results[index])
    }
    func open(_ url: URL, reveal: Bool = false) {
        if reveal || revealsResults {
            dismiss(restoreFocus: false)
            NSWorkspace.shared.activateFileViewerSelecting([url])
        } else if NSWorkspace.shared.open(url) {
            dismiss(restoreFocus: false)
        } else { message = "Öğe açılamadı; dosya taşınmış veya erişim izni eksik olabilir." }
    }
}
