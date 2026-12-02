import AppKit

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuItemValidation {
    private static let reopenNotification = Notification.Name("com.sami.gozcu.goster")
    private let store = Store()
    private var statusPanel: StatusPanelController?
    private var pendingVideos: [URL] = []
    private let permissions = GozcuPermissions()
    private let access = AccessController()
    private(set) lazy var productivity = Productivity(permissions: permissions)
    private(set) lazy var hub = ToolHub(store: store, productivity: productivity, access: access,
                                      permissions: permissions)

    func applicationDidFinishLaunching(_ notification: Notification) {
        let notifications = DistributedNotificationCenter.default()
        if hasRunningCopy {
            notifications.post(name: Self.reopenNotification, object: nil)
            NSApp.terminate(nil)
            return
        }
        notifications.addObserver(self, selector: #selector(showFromOutside),
                                  name: Self.reopenNotification, object: nil)

        connectTools()
        installMainMenu()
        hub.start()
        // Yeni sürüm uyarısı (GitHub'daki son sürüm; bildirim Payda bildirimiyle aynı izinle).
        let notifier = hub.payda.notifier
        Updater.shared.notify = { id, title, body in notifier.post(id: id, title: title, body: body) }
        notifier.onUpdateTapped = { [weak self] in self?.installUpdate() }
        Updater.shared.start()
        // Kurulu erişim yardımcısı eskiyse güncelleme kuyruğa girsin (Roblox kapalıyken uygulanır).
        access.refresh()
        NSApp.servicesProvider = self
        NSUpdateDynamicServices()

        store.setVisible(false)
        store.refreshSystem()
        applyLaunchOptions()
        if !pendingVideos.isEmpty {
            hub.openVideos(pendingVideos)
            pendingVideos.removeAll()
        }
    }

    private var hasRunningCopy: Bool {
        guard let id = Bundle.main.bundleIdentifier else { return false }
        return NSRunningApplication.runningApplications(withBundleIdentifier: id).contains {
            $0.processIdentifier != getpid() && $0.executableURL?.lastPathComponent == "Gozcu"
        }
    }

    private func connectTools() {
        let panel = StatusPanelController(
            store: store,
            onWillShow: { [weak self] in self?.productivity.dismiss(restoreFocus: false) },
            addToolItems: { [weak self] menu in self?.addToolItems(to: menu) }
        )
        statusPanel = panel
        let openTool: (HubSection) -> Void = { [weak self] section in self?.hub.show(section) }
        hub.onWillPresent = { [weak panel] in panel?.hide() }
        productivity.onWillPresent = { [weak panel] in panel?.hide() }
        store.onHub = openTool
        productivity.onHub = openTool
        store.onProductivity = { [weak self] in self?.productivity.show() }
        store.onNewCount = { [weak panel] count in panel?.updateBadge(count) }
        store.onPinChange = { [weak panel] pinned in panel?.updatePin(pinned) }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { productivity.show() }
        return false
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        guard statusPanel != nil else {
            pendingVideos.append(contentsOf: urls)
            return
        }
        hub.openVideos(urls)
    }

    func applicationWillTerminate(_ notification: Notification) {
        guard let statusPanel else { return }
        DistributedNotificationCenter.default().removeObserver(self, name: Self.reopenNotification, object: nil)
        statusPanel.shutdown()
        hub.shutdown()
    }

    @objc func openSearch(_ pasteboard: NSPasteboard, userData: String?, error: AutoreleasingUnsafeMutablePointer<NSString?>) {
        productivity.activateFromShortcut()
    }

    @objc private func showFromOutside() { productivity.show() }

    private func captureWindow(to path: String) {
        let hubWindow = hub.visibleWindow
        guard let window = hubWindow ?? statusPanel?.window else { return }
        let name = hubWindow == nil ? "panel" : "araç=\(hub.section.rawValue)"
        WindowSnapshot.write(window: window, name: name, statusFrame: statusPanel?.statusFrame, to: path)
    }

    private func applyLaunchOptions() {
        if CommandLine.arguments.contains("--arama") {
            DispatchQueue.main.async { self.productivity.show() }
        }
        if let index = CommandLine.arguments.firstIndex(of: "--araclar") {
            let destination = CommandLine.arguments.dropFirst(index + 1).first
                .flatMap(HubSection.resolve) ?? .home
            DispatchQueue.main.async { self.hub.show(destination) }
        }
        if CommandLine.arguments.contains("--sisteme-entegre") {
            store.setLaunchAtLogin(true)
            let log = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/Gozcu-oturum.txt")
            try? "enabled=\(store.launchAtLogin)".write(to: log, atomically: true, encoding: .utf8)
        }
        // İlk kurulumda paneli bir kez göster ki menü çubuğundaki simge fark edilsin.
        let key = "ilkAcilisGosterildi"
        if !CommandLine.arguments.contains("--arka-planda"),
           !UserDefaults.standard.bool(forKey: key) || CommandLine.arguments.contains("--goster") {
            UserDefaults.standard.set(true, forKey: key)
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { self.statusPanel?.show() }
        }
        // Geliştirici doğrulaması: gerçek panelin içeriğini (kendi penceremiz; ekran kaydı izni
        // gerekmez) PNG'ye yaz. Arkadaki bulanıklık pencere sunucusunda oluştuğu için görünmez.
        if let i = CommandLine.arguments.firstIndex(of: "--kendini-cek"), i + 1 < CommandLine.arguments.count {
            let path = CommandLine.arguments[i + 1]
            DispatchQueue.main.asyncAfter(deadline: .now() + 4) { self.captureWindow(to: path) }
        }
    }
}
