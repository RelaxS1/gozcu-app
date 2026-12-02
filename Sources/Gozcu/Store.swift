import AppKit
import Combine
import GozcuCore
import ServiceManagement

final class Store: ObservableObject {
    enum Tab: Int, CaseIterable { case apps, background, system }
    enum SortKey: Int, CaseIterable {
        case memory, cpu, gpu
        var title: String { ["RAM", "CPU", "GPU"][rawValue] }
    }

    @Published var tab: Tab = .apps
    @Published var sort: SortKey = .memory
    @Published var query = ""
    @Published var snapshot = ProcessSnapshot()
    @Published var stats = SystemSnapshot()
    @Published var systemItems: [SystemItem] = []
    @Published var removed: [RemovedRecord] = []
    @Published var systemScanned = false
    @Published var showSystemProcs = false
    @Published var toast: Toast?
    @Published var confirm: Confirm?
    @Published var busy: Set<String> = []
    @Published var pinned = false
    @Published var launchAtLogin = false

    @Published var showNetwork = false
    var onProductivity: (() -> Void)?
    var onHub: ((HubSection) -> Void)?
    var onNewCount: ((Int) -> Void)?
    var onPinChange: ((Bool) -> Void)?

    private let monitor = ProcessMonitor()
    private let sampler = SystemSampler()
    private let stateStore: StateStore
    private let scanner: SystemScanner
    private let sysActions: SystemActions
    private let procQueue = DispatchQueue(label: "gozcu.surec", qos: .userInitiated)
    private let sysQueue = DispatchQueue(label: "gozcu.sistem", qos: .utility)
    private var procBusy = false
    private var sysBusy = false
    private var procTimer: Timer?
    private var sysTimer: Timer?
    private var toastWork: DispatchWorkItem?
    private(set) var visible = false
    private var visibilityOwners: Set<String> = []

    init(stateStore: StateStore = StateStore()) {
        self.stateStore = stateStore
        scanner = SystemScanner(store: stateStore)
        sysActions = SystemActions(store: stateStore)
        launchAtLogin = SMAppService.mainApp.status == .enabled
    }

    deinit {
        procTimer?.invalidate()
        sysTimer?.invalidate()
        toastWork?.cancel()
    }

    var newCount: Int { systemItems.filter(\.isNew).count }

    // MARK: Yenileme

    static func runningApps() -> [AppInfo] {
        NSWorkspace.shared.runningApplications.map {
            AppInfo(pid: $0.processIdentifier,
                    name: $0.localizedName ?? $0.bundleURL?.deletingPathExtension().lastPathComponent ?? "?",
                    bundleID: $0.bundleIdentifier, bundlePath: $0.bundleURL?.path,
                    isRegular: $0.activationPolicy == .regular)
        }
    }

    func refreshProcesses() {
        guard !procBusy, confirm == nil else { return }
        procBusy = true
        let apps = Self.runningApps()
        procQueue.async { [monitor, sampler] in
            let snap = monitor.snapshot(apps: apps)
            let stats = sampler.sample(gpu: monitor.lastGPUTotal)
            DispatchQueue.main.async {
                self.snapshot = snap
                self.stats = stats
                self.procBusy = false
            }
        }
    }

    func refreshSystem() {
        guard !sysBusy else { return }
        sysBusy = true
        let paths = snapshot.allPaths
        sysQueue.async { [scanner, stateStore] in
            let known = paths.isEmpty
                ? Set(PSParser.parse(Shell.run("/bin/ps", PSParser.arguments).out).map(\.path)) : paths
            let items = scanner.scan(runningPaths: known)
            let removed = stateStore.removed
            DispatchQueue.main.async {
                self.systemItems = items
                self.removed = removed
                self.systemScanned = true
                self.sysBusy = false
                self.onNewCount?(self.newCount)
            }
        }
    }

    /// Panel açıkken sık, kapalıyken yalnız "yeni öğe" rozeti için seyrek tarama.
    func setVisible(_ requested: Bool, owner: String = "panel") {
        if requested { visibilityOwners.insert(owner) } else { visibilityOwners.remove(owner) }
        let v = !visibilityOwners.isEmpty
        if v == visible, sysTimer != nil { return }
        visible = v
        procTimer?.invalidate()
        sysTimer?.invalidate()
        if v {
            refreshProcesses()
            refreshSystem()
            procTimer = schedule(2) { [weak self] in self?.refreshProcesses() }
            sysTimer = schedule(20) { [weak self] in self?.refreshSystem() }
        } else {
            procTimer = nil
            sysTimer = schedule(180) { [weak self] in self?.refreshSystem() }
        }
    }

    private func schedule(_ interval: TimeInterval, _ block: @escaping () -> Void) -> Timer {
        let t = Timer(timeInterval: interval, repeats: true) { _ in block() }
        t.tolerance = interval * 0.15
        RunLoop.main.add(t, forMode: .common)
        return t
    }

    // MARK: Bildirim

    func show(_ text: String, _ kind: Toast.Kind = .ok) {
        toastWork?.cancel()
        let t = Toast(text: text, kind: kind)
        toast = t
        let work = DispatchWorkItem { [weak self] in
            if self?.toast?.id == t.id { self?.toast = nil }
        }
        toastWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + (kind == .ok ? 3.5 : 7), execute: work)
    }

    func report(_ outcome: ActionOutcome, success: String) {
        switch outcome {
        case .ok: show(success, .ok)
        case .cancelled: show("Vazgeçildi; hiçbir şey değişmedi.", .warn)
        case .notFound: show("Süreç zaten kapanmış.", .warn)
        case .refused(let m): show(m, .warn)
        case .failed(let m): show("Olmadı: \(m)", .error)
        }
    }

    // System mutations share the scanner queue so neither can race the stored records.
    func runSystemAction(_ busyID: String, success: String, _ work: @escaping (SystemActions) -> ActionOutcome) {
        busy.insert(busyID)
        sysQueue.async { [sysActions] in
            let o = work(sysActions)
            DispatchQueue.main.async {
                self.busy.remove(busyID)
                self.report(o, success: success)
                self.refreshSystem()
            }
        }
    }

    // MARK: Uygulama

    func togglePin() {
        pinned.toggle()
        onPinChange?(pinned)
    }

    func setLaunchAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            launchAtLogin = SMAppService.mainApp.status == .enabled
            show(launchAtLogin ? "Gözcü oturum açılışında başlayacak." : "Açılışta başlatma kapatıldı.")
        } catch {
            launchAtLogin = SMAppService.mainApp.status == .enabled
            show("Açılış ayarı değiştirilemedi: \(error.localizedDescription)", .error)
        }
    }

    // MARK: Anlık görüntü desteği (eşzamanlı yükleme)

    func loadSynchronously() {
        let apps = Self.runningApps()
        _ = monitor.snapshot(apps: apps)
        usleep(700_000)
        snapshot = monitor.snapshot(apps: apps)
        _ = sampler.sample(gpu: nil)
        usleep(300_000)
        stats = sampler.sample(gpu: monitor.lastGPUTotal)
        systemItems = scanner.scan(runningPaths: snapshot.allPaths)
        removed = stateStore.removed
        systemScanned = true
    }
}
