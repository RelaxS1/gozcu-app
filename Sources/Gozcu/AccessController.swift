import AppKit
import Combine
import GozcuCore

/// Engelsiz Erişim: kurulu erişim yardımcısının (bekçi + yerel DPI motoru + DoH) istemcisi.
///
/// Yardımcı, seçilen uygulamaları yerel vekil üzerinden açar. Yardımcının kurulumu/güncellemesi
/// Roblox açıkken ertelenir (açık oyunun bağlantısı korunur) ve Roblox kapanınca kendiliğinden uygulanır.
@MainActor
final class AccessController: ObservableObject {
    @Published private(set) var status: AccessStatus?
    @Published private(set) var targets: [AccessTarget] = []
    @Published private(set) var busy = false
    @Published private(set) var message = ""
    @Published private(set) var reachability: [String: Bool] = [:]
    @Published private(set) var pendingSetup: Bool
    @Published private(set) var bundledVersion: String?
    /// Kurulu bekçinin gerçek sürümü (yeni yardımcının `status` çıktısı kendi sürümünü yazdığı için ayrıca okunur).
    @Published private(set) var installedVersion: String?

    private var monitor: Timer?
    private var deferredMonitor: Timer?
    private var terminationObserver: NSObjectProtocol?
    private var deferredFailures = 0
    private let pendingKey = "RobloxAccessInstallPending"
    private var refreshing = false
    private let workQueue = DispatchQueue(label: "gozcu.erisim", qos: .utility)
    nonisolated private static let robloxBundleID = "com.roblox.RobloxPlayer"

    private var helper: URL { Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/RobloxAccessCLI") }
    var helperAvailable: Bool { FileManager.default.isExecutableFile(atPath: helper.path) }

    /// Kurulu bekçi, Gözcü'nün getirdiği yardımcıdan eskiyse çoklu uygulama desteği henüz etkin değildir.
    var helperOutdated: Bool {
        guard let status, status.installed, let bundledVersion else { return false }
        return installedVersion != bundledVersion || status.activeVersion == "legacy"
    }

    nonisolated private static var installedHelper: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/RobloxAc/RobloxAccessCLI")
    }

    init() {
        pendingSetup = UserDefaults.standard.bool(forKey: pendingKey)
        terminationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didTerminateApplicationNotification, object: nil, queue: .main
        ) { [weak self] notification in
            guard let application = notification.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication,
                  application.bundleIdentifier == Self.robloxBundleID else { return }
            Task { @MainActor [weak self] in
                self?.deferredFailures = 0
                self?.attemptDeferredSetup()
            }
        }
        if pendingSetup { beginDeferredChecks() }
        loadBundledVersion()
    }

    deinit {
        monitor?.invalidate()
        deferredMonitor?.invalidate()
        if let terminationObserver { NSWorkspace.shared.notificationCenter.removeObserver(terminationObserver) }
    }

    // MARK: - Durum

    func startMonitoring() {
        refresh()
        guard monitor == nil else { return }
        monitor = Timer.scheduledTimer(withTimeInterval: 3, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refresh() }
        }
        monitor?.tolerance = 1
    }

    func stopMonitoring() { monitor?.invalidate(); monitor = nil }

    func refresh() {
        guard !refreshing, !busy, helperAvailable else { return }
        refreshing = true
        let path = helper.path
        workQueue.async { [weak self] in
            let statusResult = Shell.run(path, ["status", "--json"], timeout: 6)
            let value = statusResult.ok ? try? JSONDecoder().decode(AccessStatus.self, from: Data(statusResult.out.utf8)) : nil
            let targetsResult = Shell.run(path, ["targets", "--json"], timeout: 6)
            let targets = targetsResult.ok ? try? JSONDecoder().decode([AccessTarget].self, from: Data(targetsResult.out.utf8)) : nil
            let installed = Shell.run(Self.installedHelper.path, ["--version"], timeout: 4)
            let installedVersion = installed.ok ? installed.out.trimmingCharacters(in: .whitespacesAndNewlines) : nil
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.refreshing = false
                self.installedVersion = installedVersion
                if let value { self.status = value } else {
                    self.message = "Erişim yardımcısının durumu okunamadı. Yardımcıyı güncelleyebilirsin."
                }
                if let targets { self.targets = targets }
                self.autoQueueUpdateIfNeeded()
            }
        }
    }

    func liveStatus(for target: AccessTarget) -> AccessTargetStatus? {
        status?.targets?.first { $0.bundleID == target.bundleID }
    }

    private func loadBundledVersion() {
        guard helperAvailable else { return }
        let path = helper.path
        workQueue.async { [weak self] in
            let result = Shell.run(path, ["--version"], timeout: 4)
            let version = result.ok ? result.out.trimmingCharacters(in: .whitespacesAndNewlines) : nil
            Task { @MainActor [weak self] in
                self?.bundledVersion = version
                self?.refresh()
            }
        }
    }

    /// Eski bekçi çoklu uygulama bilmez; kurulum hazırlanır ve Roblox kapalıyken kendiliğinden uygulanır.
    private func autoQueueUpdateIfNeeded() {
        guard helperOutdated, status?.installed == true, !pendingSetup, !busy else { return }
        queueSetup()
    }

    // MARK: - Kurulum / güncelleme

    private var gameRunning: Bool {
        NSWorkspace.shared.runningApplications.contains { $0.bundleIdentifier == Self.robloxBundleID }
    }

    private func beginDeferredChecks() {
        guard deferredMonitor == nil else { return }
        let timer = Timer(timeInterval: 10, repeats: true) { [weak self] _ in
            Task { @MainActor [weak self] in self?.attemptDeferredSetup() }
        }
        timer.tolerance = 2
        deferredMonitor = timer
        RunLoop.main.add(timer, forMode: .common)
        DispatchQueue.main.async { [weak self] in self?.attemptDeferredSetup() }
    }

    func queueSetup() {
        pendingSetup = true
        UserDefaults.standard.set(true, forKey: pendingKey)
        deferredFailures = 0
        message = gameRunning
            ? "Yardımcı güncellemesi hazır. Roblox kapandığında otomatik uygulanacak; açık oyun korunuyor."
            : "Yardımcı güncelleniyor…"
        beginDeferredChecks()
        attemptDeferredSetup()
    }

    private func attemptDeferredSetup() {
        guard pendingSetup, !busy, !gameRunning, helperAvailable, deferredFailures < 2 else { return }
        performSetup(deferred: true)
    }

    func install() {
        if gameRunning { queueSetup(); return }
        performSetup(deferred: false)
    }

    private func performSetup(deferred: Bool) {
        let configuration = Bundle.main.bundleURL.appendingPathComponent("Contents/Resources/RobloxAccess/spoofdpi.toml")
        let engine = ["/opt/homebrew/bin/spoofdpi", "/usr/local/bin/spoofdpi"]
            .first { FileManager.default.isExecutableFile(atPath: $0) }
        guard let engine else { message = "SpoofDPI ağ motoru bulunamadı (Homebrew: brew install spoofdpi)."; return }
        run([["apply-update"], ["install", "--config", configuration.path, "--engine", engine], ["enable"]],
            success: "Erişim yardımcısı güncellendi; seçtiğin uygulamalar artık korunuyor.") { [weak self] success in
            guard let self else { return }
            if success {
                self.pendingSetup = false
                UserDefaults.standard.set(false, forKey: self.pendingKey)
                self.deferredMonitor?.invalidate(); self.deferredMonitor = nil
            } else if deferred {
                if self.gameRunning {
                    self.message = "Roblox yeniden açıldı; güncelleme bir sonraki kapanışı bekliyor."
                } else {
                    self.deferredFailures += 1
                    if self.deferredFailures >= 2 { self.deferredMonitor?.invalidate(); self.deferredMonitor = nil }
                }
            }
        }
    }

    // MARK: - Uygulamalar

    func setEnabled(_ enabled: Bool) {
        run([[enabled ? "enable" : "disable"]],
            success: enabled ? "Seçtiğin uygulamalar açılırken otomatik korunacak." : "Otomatik koruma kapatıldı.")
    }

    /// Kullanıcının seçtiği .app paketini listeye ekler.
    func add(applicationAt url: URL) {
        guard let bundle = Bundle(url: url), let bundleID = bundle.bundleIdentifier else {
            message = "Seçilen öğe geçerli bir uygulama değil."
            return
        }
        guard bundleID != Bundle.main.bundleIdentifier else { message = "Gözcü’nün kendisi eklenemez."; return }
        guard !targets.contains(where: { $0.bundleID == bundleID }) else {
            message = "\(FileManager.default.displayName(atPath: url.path)) zaten listede."
            return
        }
        let name = (bundle.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String)
            ?? (bundle.object(forInfoDictionaryKey: "CFBundleName") as? String)
            ?? url.deletingPathExtension().lastPathComponent
        let path = helper.path
        busy = true
        workQueue.async { [weak self] in
            let detected = Shell.run(path, ["detect-kind", url.path], timeout: 6)
            let kind = detected.ok ? detected.out.trimmingCharacters(in: .whitespacesAndNewlines) : "env"
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.busy = false
                var list = self.targets
                list.append(AccessTarget(bundleID: bundleID, name: name, bundlePath: url.path,
                                         kind: ["roblox", "chromium", "env"].contains(kind) ? kind : "env"))
                self.save(list, success: "\(name) eklendi. Bir sonraki açılışında korunacak.")
            }
        }
    }

    func remove(_ target: AccessTarget) {
        save(targets.filter { $0.bundleID != target.bundleID }, success: "\(target.name) listeden çıkarıldı.")
    }

    private func save(_ list: [AccessTarget], success: String) {
        guard let data = try? JSONEncoder().encode(list), let json = String(data: data, encoding: .utf8) else { return }
        run([["targets", "set", "--json", json]], success: success)
    }

    func launch(_ target: AccessTarget) {
        let launch = ["launch", target.bundleID]
        if target.kind == "roblox", liveStatus(for: target)?.running == false {
            guard !busy, helperAvailable else { return }
            message = "Roblox sürümü denetleniyor…"
            run([["update-roblox"], launch], success: "Roblox korumalı olarak açılıyor…")
        } else {
            run([launch], success: "\(target.name) korumalı olarak açılıyor…")
        }
    }

    func updateRoblox() {
        guard !busy, helperAvailable else { return }
        message = "Roblox güncellemesi denetleniyor…"
        run([["update-roblox"]], success: nil)
    }

    func relaunch(_ target: AccessTarget) {
        run([["relaunch", target.bundleID]], success: "\(target.name) korumalı olarak yeniden açılıyor…")
    }

    /// Yerel vekil üzerinden engelli olabilecek sitelere gerçekten ulaşılabildiğini sınar.
    func checkReachability() {
        guard !busy, status?.proxyRunning == true else { return }
        busy = true
        reachability = [:]
        let hosts = ["www.roblox.com", "discord.com"]
        workQueue.async { [weak self] in
            var results: [String: Bool] = [:]
            for host in hosts {
                let response = Shell.run("/usr/bin/curl", ["--proxy", "http://127.0.0.1:18080", "--silent",
                    "--show-error", "--output", "/dev/null", "--write-out", "%{http_code}",
                    "--connect-timeout", "8", "--max-time", "15", "https://\(host)/"], timeout: 18)
                let code = Int(response.out.trimmingCharacters(in: .whitespacesAndNewlines)) ?? 0
                results[host] = response.ok && (200..<400).contains(code)
            }
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.busy = false
                self.reachability = results
                let ok = results.values.filter { $0 }.count
                self.message = "Bağlantı sınaması: \(ok)/\(results.count) site korumalı yoldan açıldı."
                self.refresh()
            }
        }
    }

    // MARK: - Komut çalıştırma

    private func run(_ commands: [[String]], success: String?, completion: ((Bool) -> Void)? = nil) {
        guard !busy, helperAvailable else { return }
        busy = true
        let path = helper.path
        workQueue.async { [weak self] in
            var outcome = ShellResult(status: 0)
            for arguments in commands {
                let timeout: Double
                switch arguments.first {
                case "update-roblox": timeout = 600
                case "apply-update": timeout = 180
                default: timeout = 40
                }
                outcome = Shell.run(path, arguments, timeout: timeout)
                if !outcome.ok { break }
            }
            let ok = outcome.ok
            let error = String(outcome.err.trimmingCharacters(in: .whitespacesAndNewlines).prefix(400))
            Task { @MainActor [weak self] in
                guard let self else { return }
                self.busy = false
                self.message = ok ? (success ?? outcome.out.trimmingCharacters(in: .whitespacesAndNewlines))
                    : (error.isEmpty ? "İşlem tamamlanamadı. Erişim yardımcısını denetle." : error)
                completion?(ok)
                self.refresh()
            }
        }
    }
}
