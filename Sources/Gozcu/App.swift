import AppKit
import GozcuCore

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSMenuItemValidation {
    private static let reopenNotification = Notification.Name("com.sami.gozcu.goster")
    private lazy var store = Store()
    private var statusPanel: StatusPanelController?
    private var pendingVideos: [URL] = []
    private let permissions = GozcuPermissions()
    private lazy var access = AccessController()
    private var startupGate: StartupGate?
    private var awakeObservers: [NSObjectProtocol] = []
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
        Raporlayici.shared.baslat { [weak self] in self?.reportSummary() ?? [:] }

        let gate = StartupGate(permissions: permissions, updater: .shared) { [weak self] in
            self?.startupGate = nil
            self?.startTools()
        }
        startupGate = gate
        gate.start()
        if let index = CommandLine.arguments.firstIndex(of: "--kendini-cek"), index + 1 < CommandLine.arguments.count {
            let path = CommandLine.arguments[index + 1]
            DispatchQueue.main.asyncAfter(deadline: .now() + 4) { self.captureWindow(to: path) }
        }
    }

    private func startTools() {
        KeepAwake.shared.restore()
        watchAwakeApps()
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

    /// Sürekli açık listesindeki uygulamalar açılıp kapandıkça uyku engelini güncelle.
    private func watchAwakeApps() {
        let workspace = NSWorkspace.shared
        let update = {
            KeepAwake.shared.updateRunning(Set(workspace.runningApplications.compactMap(\.bundleIdentifier)))
        }
        update()
        for name in [NSWorkspace.didLaunchApplicationNotification, NSWorkspace.didTerminateApplicationNotification] {
            awakeObservers.append(workspace.notificationCenter.addObserver(forName: name, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { update() }
            })
        }
    }

    @objc func toggleKeepAwake() {
        let want = !KeepAwake.shared.isOn
        if !KeepAwake.shared.set(want) {
            Self.alert("Sürekli açık", "macOS uyku engelini kabul etmedi; Mac her zamanki gibi uyuyabilir.")
        }
        statusPanel?.updateBadge(store.newCount)
    }

    private var hasRunningCopy: Bool {
        guard let id = Bundle.main.bundleIdentifier else { return false }
        return NSRunningApplication.runningApplications(withBundleIdentifier: id).contains {
            $0.processIdentifier != getpid() && $0.executableURL?.lastPathComponent == "Gozcu"
        }
    }

    /// Rapor için araç/ayar özeti (kişisel veri yok: e-posta, numara, ad yazılmaz).
    private func reportSummary() -> [String: String] {
        var summary: [String: String] = [
            "erisilebilirlik": "\(AXIsProcessTrusted())",
            "acilistaBaslat": "\(store.launchAtLogin)",
            "surekliAcik": "\(KeepAwake.shared.isOn)",
            "noktalama": "\(UserDefaults.standard.object(forKey: "noktalamaDuzelticiAcik") as? Bool ?? true)",
            "araclarHazir": "\(statusPanel != nil)",
        ]
        guard statusPanel != nil else { return summary }   // araçlar başlamadan hub oluşturulmasın
        let payda = hub.payda
        summary["paydaGiris"] = "\(payda.signedInEmail != nil)"
        summary["paydaHazir"] = "\(payda.isReady)"
        summary["paydaOrtam"] = payda.settings.environment.rawValue
        summary["paydaKart"] = "\(payda.settings.showCustomerCard)"
        summary["paydaListeIsaretleri"] = "\(payda.settings.listBadgesEnabled)"
        summary["paydaHesapEslemesi"] = "\(payda.settings.mappings.count)"
        summary["hazirYanitlar"] = "\(hub.replies.library.expansionEnabled)"
        summary["ferdiumMasasi"] = hub.masa.ayarlar.acik ? "\(hub.masa.hal.rawValue) · \(hub.masa.ayarlar.klasorler.count) klasör" : "kapalı"
        return summary
    }

    private func connectTools() {
        let panel = StatusPanelController(
            store: store,
            openTools: { [weak self] in self?.hub.show(.home) },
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
        if let startupGate { startupGate.present() }
        else if !flag, statusPanel != nil { hub.show(.home) }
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
        DistributedNotificationCenter.default().removeObserver(self, name: Self.reopenNotification, object: nil)
        startupGate?.stop()
        guard let statusPanel else { return }
        statusPanel.shutdown()
        hub.shutdown()
    }

    @objc func openSearch(_ pasteboard: NSPasteboard, userData: String?, error: AutoreleasingUnsafeMutablePointer<NSString?>) {
        if let startupGate { startupGate.present() }
        else if statusPanel != nil { productivity.activateFromShortcut() }
    }

    @objc private func showFromOutside() {
        if let startupGate { startupGate.present() }
        else if statusPanel != nil { hub.show(.home) }
    }

    private func captureWindow(to path: String) {
        if let window = startupGate?.visibleWindow {
            WindowSnapshot.write(window: window, name: "açılış", statusFrame: nil, to: path)
            return
        }
        guard statusPanel != nil else { return }
        let hubWindow = hub.visibleWindow
        guard let window = hubWindow ?? statusPanel?.window else { return }
        let name = hubWindow == nil ? "panel" : "araç=\(hub.section.rawValue)"
        WindowSnapshot.write(window: window, name: name, statusFrame: statusPanel?.statusFrame, to: path)
    }

    private func applyLaunchOptions() {
        let arguments = CommandLine.arguments
        if arguments.contains("--arama") {
            productivity.show()
        } else if let index = arguments.firstIndex(of: "--araclar") {
            let destination = arguments.dropFirst(index + 1).first.flatMap(HubSection.resolve) ?? .home
            hub.show(destination)
        } else if arguments.contains("--goster") {
            statusPanel?.show()
        } else if !arguments.contains("--arka-planda"), pendingVideos.isEmpty {
            hub.show(.home)
        }
        if arguments.contains("--sisteme-entegre") {
            store.setLaunchAtLogin(true)
            let log = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/Gozcu-oturum.txt")
            try? "enabled=\(store.launchAtLogin)".write(to: log, atomically: true, encoding: .utf8)
        }
    }
}
