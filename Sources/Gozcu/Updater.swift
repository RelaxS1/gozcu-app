import AppKit
import CryptoKit
import GozcuCore
import SwiftUI

/// Açılışta ve uygulama çalışırken GitHub'daki kararlı Mac sürümünü denetler. Yeni sürüm arka planda iner, doğrulanır ve
/// kullanıcı bir işin ortasında değilken kendiliğinden kurulur (kurallar: `AutoUpdate`). Mevcut paket yalnız bütünlük ve imza
/// doğrulamasından sonra değiştirilir.
@MainActor
final class Updater: ObservableObject {
    static let shared = Updater()
    nonisolated static let assetPrefix = "Gozcu-Mac-"
    nonisolated static let assetSuffix = ".zip"

    enum Verification {
        case current
        case updateRequired(ReleaseUpdate)
        case unavailable(String)
    }

    /// Yayımlanmış yeni sürüm. Turuncu "Güncelle" düğmesi yalnız `needsClick` iken görünür.
    @Published private(set) var available: ReleaseUpdate?
    @Published private(set) var busy = false
    var onChange: (() -> Void)?
    /// Bildirim gönderici (Payda köprüsünün bildirimi; izin bir kez sorulur).
    var notify: ((_ id: String, _ title: String, _ body: String) -> Void)?
    /// Kullanıcı bir işin ortasında mı (form, video, oto tıklama…).
    var isBusy: () -> Bool = { false }
    /// Sınamada yeni kopya açılmaz.
    var reopens = true
    /// Uygulamayı kapatır (sınamada değiştirilir).
    var quit: () -> Void = { NSApp.terminate(nil) }
    private var timer: Timer?
    private var installTimer: Timer?
    /// İnmiş ve doğrulanmış paket, kurulacağı anı bekliyor.
    private var ready: (update: ReleaseUpdate, app: URL, work: URL, since: Date)?
    private var preparing = false
    private var previewClick = false
    private var attempts: AutoUpdate.Attempts {
        get {
            UserDefaults.standard.data(forKey: "guncellemeDenemesi")
                .flatMap { try? JSONDecoder().decode(AutoUpdate.Attempts.self, from: $0) } ?? AutoUpdate.Attempts()
        }
        set { UserDefaults.standard.set(try? JSONEncoder().encode(newValue), forKey: "guncellemeDenemesi") }
    }
    /// Sessiz kurulum bu sürümde denendi, olmadı: artık kullanıcıya gösterilir.
    var needsClick: Bool { previewClick || (available.map { attempts.version == $0.version } ?? false) }
    private var notifiedVersion: String? {
        get { UserDefaults.standard.string(forKey: "guncellemeBildirilen") }
        set { UserDefaults.standard.set(newValue, forKey: "guncellemeBildirilen") }
    }

    static var currentVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"
    }

    /// Yalnız paketlenmiş uygulamada (swift run ikilisinde güncellenecek bir paket yok).
    var canInstall: Bool { Bundle.main.bundleURL.pathExtension == "app" }

    func start() {
        guard canInstall, timer == nil, !CommandLine.arguments.contains("--guncelleme-yok") else { return }
        timer = Timer.scheduledTimer(withTimeInterval: AutoUpdate.checkEvery, repeats: true) { _ in
            Task { @MainActor in await Updater.shared.check(manual: false) }
        }
        timer?.tolerance = 60
    }

    /// Yeni sürümü kullanıcıyı bekletmeden indirip doğrular; kurulum boş anı bekler.
    func prepareInBackground() async {
        guard canInstall, let update = available, update.sha256 != nil, !busy, !preparing, ready?.update != update,
              attempts.allows(update.version, now: Date()) else { return }
        preparing = true
        defer { preparing = false }
        discardReady()
        let work = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-guncelleme-\(UUID().uuidString)")
        switch await Self.prepare(update, in: work, sameSignatureAs: Bundle.main.bundleURL) {
        case .failure(let problem):
            try? FileManager.default.removeItem(at: work)
            Raporlayici.shared.gunluk("guncelleme", "arka planda hazırlanamadı: \(problem.text)")
        case .success(let app):
            ready = (update, app, work, Date())
            installTimer = Timer.scheduledTimer(withTimeInterval: 10, repeats: true) { _ in
                Task { @MainActor in await Updater.shared.installWhenQuiet() }
            }
        }
    }

    private func discardReady() {
        installTimer?.invalidate()
        installTimer = nil
        if let ready { try? FileManager.default.removeItem(at: ready.work) }
        ready = nil
    }

    /// Roblox açıkken /Applications değiştirilmez (sahip kuralı); oyun kapanınca kurulur. Roblox kapatılınca da menü çubuğunda
    /// penceresiz çalışmayı sürdürür (`-launchToTray`): oyun, penceresi varsa açıktır (küçültülmüş ya da başka masaüstünde de olsa).
    static var gameRunning: Bool {
        let players = NSRunningApplication.runningApplications(withBundleIdentifier: "com.roblox.RobloxPlayer").map(\.processIdentifier)
        guard !players.isEmpty else { return false }
        guard let windows = CGWindowListCopyWindowInfo(.optionAll, kCGNullWindowID) as? [[String: Any]] else { return true }
        return windows.contains { window in
            guard let owner = window[kCGWindowOwnerPID as String] as? pid_t, players.contains(owner) else { return false }
            let bounds = window[kCGWindowBounds as String] as? [String: Any]
            return AutoUpdate.isGameWindow(layer: window[kCGWindowLayer as String] as? Int ?? 0,
                                           width: bounds?["Width"] as? Double ?? 0, height: bounds?["Height"] as? Double ?? 0)
        }
    }

    private func installWhenQuiet() async {
        guard let ready, !busy, !Self.gameRunning else { return }
        // Yalnız gerçek klavye/fare: OtoTıklayıcı'nın ürettiği olaylar sayılmaz.
        let idle = CGEventSource.secondsSinceLastEventType(.hidSystemState, eventType: CGEventType(rawValue: ~0)!)
        guard AutoUpdate.mayInstall(waited: Date().timeIntervalSince(ready.since), idle: idle, busy: isBusy()) else { return }
        _ = await installQuietly()
    }

    /// Deneme hakkı varsa tıklama beklemeden kurar. Hata metni; hak yoksa nil (düğme görünür kalır).
    func installQuietly(hidden: Bool = true) async -> String? {
        guard let update = available, !busy else { return nil }
        var tried = attempts
        guard tried.begin(update.version, now: Date()) else { discardReady(); return nil }
        attempts = tried
        let problem = await install(hidden: hidden)
        if let problem {
            Raporlayici.shared.gunluk("guncelleme", "sessiz kurulum olmadı: \(problem)")
            discardReady()
            onChange?()
        }
        return problem
    }

    var mayInstallQuietly: Bool { available.map { attempts.allows($0.version, now: Date()) } ?? false }

    @discardableResult
    func check(manual: Bool) async -> String {
        switch await verify() {
        case .updateRequired(let found):
            await prepareInBackground()
            if needsClick, !busy, notifiedVersion != found.version {
                notifiedVersion = found.version
                notify?("gozcu-guncelleme-\(found.version)", "Gözcü \(found.version) kendiliğinden kurulamadı",
                        "Kurmak için bu bildirime tıkla (ya da menü çubuğundaki Gözcü simgesine sağ tıkla → Güncelle).")
            }
            return needsClick ? "Yeni sürüm var: \(found.version)" : "Gözcü \(found.version) arka planda indi; boş bir anda kendiliğinden kurulacak."
        case .current:
            return "Gözcü güncel (\(Self.currentVersion))."
        case .unavailable(let message):
            return message
        }
    }

    /// Açılışta yalnız yeni sürüm bilgisi alınır. Ulaşılamayan ya da geçersiz yanıt açılışa izin vermez.
    func verify() async -> Verification {
        switch await Self.fetchRelease() {
        case .failure(let problem):
            return .unavailable(problem.text)
        case .success(let release):
            guard ReleaseUpdate.isNewer(release.version, than: Self.currentVersion) else {
                setAvailable(nil)
                return .current
            }
            guard let package = release.package, package.sha256 != nil else {
                setAvailable(nil)
                return .unavailable("Gözcü \(release.version) için doğrulanabilir Mac paketi henüz hazır değil.")
            }
            setAvailable(package)
            return .updateRequired(package)
        }
    }

    private func setAvailable(_ package: ReleaseUpdate?) {
        guard package != available else { return }
        available = package
        onChange?()
    }

    private nonisolated static func fetchRelease() async -> Result<ReleaseUpdate.Published, Problem> {
        var request = URLRequest(url: ReleaseUpdate.latestURL,
                                 cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 12)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("Gozcu-Guncelleme", forHTTPHeaderField: "User-Agent")
        guard let (data, response) = try? await URLSession.shared.data(for: request),
              (response as? HTTPURLResponse)?.statusCode == 200 else {
            return .failure(Problem(text: "Güncelleme sunucusuna ulaşılamadı. İnternet bağlantısını denetleyip yeniden dene."))
        }
        guard let release = ReleaseUpdate.readPublished(data, assetPrefix: assetPrefix, assetSuffix: assetSuffix) else {
            return .failure(Problem(text: "Kararlı Mac sürümü doğrulanamadı. Daha sonra yeniden dene."))
        }
        return .success(release)
    }

    /// İndir → doğrula → kapat → değiştir → yeniden aç. Hata olursa kurulu uygulamaya dokunulmaz.
    func install(hidden: Bool = true) async -> String? {
        guard let update = available, !busy else { return nil }
        guard canInstall else { return "Bu kopya paketlenmiş uygulama değil; güncellenemez." }
        let destination = Bundle.main.bundleURL
        guard FileManager.default.isWritableFile(atPath: destination.deletingLastPathComponent().path) else {
            return "\(destination.deletingLastPathComponent().path) klasörüne yazılamıyor. Kurulum komutunu Terminal’de çalıştır."
        }
        busy = true
        onChange?()
        defer { busy = false; onChange?() }
        let prepared = ready?.update == update ? ready : nil
        let work = prepared?.work ?? FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-guncelleme-\(UUID().uuidString)")
        var handedOff = false
        defer { if !handedOff { try? FileManager.default.removeItem(at: work) } }
        do {
            let newApp: URL
            if let prepared { newApp = prepared.app } else {
                switch await Self.prepare(update, in: work, sameSignatureAs: destination) {
                case .failure(let problem): return problem.text
                case .success(let app): newApp = app
                }
            }

            // Hedefle aynı diskte doğrulamayı ve kopyalamayı tamamla. Çalışan sürüm ancak
            // yer değiştirme başlayınca taşınır. Başarısız taşımada çalışan sürümü geri getir.
            let staging = destination.deletingLastPathComponent()
                .appendingPathComponent(".gozcu-guncelleme-\(UUID().uuidString)")
            let stagedApp = staging.appendingPathComponent("Gozcu.app")
            try FileManager.default.createDirectory(at: staging, withIntermediateDirectories: false)
            defer { if !handedOff { try? FileManager.default.removeItem(at: staging) } }
            let copy = await Task.detached(priority: .utility) {
                Self.run("/usr/bin/ditto", [newApp.path, stagedApp.path]).status == 0
                && Self.run("/usr/bin/codesign", ["--verify", "--strict", "--deep", stagedApp.path]).status == 0
            }.value
            guard copy else { return "Yeni paket kurulum klasörüne güvenle hazırlanamadı." }

            let script = work.appendingPathComponent("degistir.sh")
            try #"""
            #!/bin/bash
            while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
            destination=$2
            staging=$3
            work=$4
            hidden=$5
            ac() {
              case "$hidden" in
                1) /usr/bin/open -g "$1" --args --arka-planda ;;
                0) /usr/bin/open "$1" ;;
              esac
            }
            if /bin/mv "$destination" "$staging/Onceki.app"; then
              if /bin/mv "$staging/Gozcu.app" "$destination"; then
                /bin/rm -rf "$staging"
              elif /bin/mv "$staging/Onceki.app" "$destination"; then
                /bin/rm -rf "$staging"
              else
                ac "$staging/Onceki.app"
                exit 1
              fi
            else
              /bin/rm -rf "$staging"
            fi
            ac "$destination"
            /bin/rm -rf "$work"
            """#.write(to: script, atomically: true, encoding: .utf8)
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/bash")
            process.arguments = [script.path, String(getpid()), destination.path, staging.path, work.path,
                                 reopens ? (hidden ? "1" : "0") : "-"]
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            try process.run()
            handedOff = true
            quit()
            return nil
        } catch {
            return "Güncelleme başarısız: \(error.localizedDescription)"
        }
    }

    /// Yalnız `--payda-form-onizleme`: düğmenin çizimi için sahte "yeni sürüm" (ağ yok, kurulmaz).
    func showPreviewUpdate(version: String) {
        previewClick = true
        available = ReleaseUpdate(version: version, assetName: "\(Self.assetPrefix)\(version)\(Self.assetSuffix)",
                                  downloadURL: URL(string: "https://github.com/\(ReleaseUpdate.repository)")!, sha256: nil)
    }

    /// Görünür düğmeden: güncelle, olmazsa nedenini pencerede söyle.
    func installFromButton() {
        Task {
            guard let problem = await install() else { return }
            Raporlayici.shared.gunluk("guncelleme", "güncelleme kurulamadı: \(problem)")
            let alert = NSAlert()
            alert.messageText = "Güncellenemedi"
            alert.informativeText = problem
            NSApp.activate(ignoringOtherApps: true)
            alert.runModal()
        }
    }

    struct Problem: Error, Sendable { let text: String }

    /// İndir → SHA-256 → aç → imza geçerli mi → kurulu uygulamayla AYNI imza mı. Kurulu uygulamaya dokunmaz.
    nonisolated static func prepare(_ update: ReleaseUpdate, in work: URL, sameSignatureAs installed: URL) async -> Result<URL, Problem> {
        do {
            try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
            var request = URLRequest(url: update.downloadURL, timeoutInterval: 300)
            request.setValue("Gozcu-Guncelleme", forHTTPHeaderField: "User-Agent")
            let (downloaded, response) = try await URLSession.shared.download(for: request)
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { return .failure(Problem(text: "İndirme başarısız.")) }
            let zip = work.appendingPathComponent(update.assetName)
            try FileManager.default.moveItem(at: downloaded, to: zip)
            if let expected = update.sha256 {
                let file = try FileHandle(forReadingFrom: zip)
                defer { try? file.close() }
                var hash = SHA256()
                while let block = try file.read(upToCount: 1024 * 1024), !block.isEmpty { hash.update(data: block) }
                let actual = hash.finalize().map { String(format: "%02x", $0) }.joined()
                guard actual == expected else { return .failure(Problem(text: "İndirilen dosya bozuk (SHA-256 tutmadı); kurulmadı.")) }
            }
            let unpacked = work.appendingPathComponent("paket")
            guard run("/usr/bin/ditto", ["-x", "-k", zip.path, unpacked.path]).status == 0 else { return .failure(Problem(text: "Paket açılamadı.")) }
            let newApp = unpacked.appendingPathComponent("Gozcu.app")
            guard FileManager.default.fileExists(atPath: newApp.path) else { return .failure(Problem(text: "Pakette Gozcu.app yok.")) }
            guard Bundle(url: newApp)?.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String == update.version else {
                return .failure(Problem(text: "Paketin sürümü yayımlanan sürümle eşleşmiyor; kurulmadı."))
            }
            guard run("/usr/bin/codesign", ["--verify", "--strict", "--deep", newApp.path]).status == 0 else {
                return .failure(Problem(text: "Yeni sürümün imzası geçersiz; kurulmadı."))
            }
            // Aynı imza: Erişilebilirlik izni korunur ve başkasının imzaladığı paket kurulmaz.
            let mine = designatedRequirement(installed.path), theirs = designatedRequirement(newApp.path)
            guard let mine, mine == theirs else { return .failure(Problem(text: "Yeni sürüm farklı bir imzayla gelmiş; güvenlik için kurulmadı.")) }
            return .success(newApp)
        } catch {
            return .failure(Problem(text: "Güncelleme başarısız: \(error.localizedDescription)"))
        }
    }

    /// `Gozcu --guncelleme-sinama [kurulu.app]`: GitHub'daki son Mac paketini gerçekten indirip doğrular, KURMAZ.
    static func selfCheck(installed: URL) async -> Int32 {
        let update: ReleaseUpdate
        switch await fetchRelease() {
        case .failure(let problem): print("✗ \(problem.text)"); return 1
        case .success(let release):
            guard let package = release.package else { print("✗ Mac paketi henüz hazır değil."); return 1 }
            update = package
        }
        print("son sürüm \(update.version) · paket \(update.assetName) · sha256 \(update.sha256 == nil ? "yok" : "var")")
        print("kurulu \(installed.path): yeni mi? \(ReleaseUpdate.isNewer(update.version, than: Bundle(url: installed)?.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0") ? "evet" : "hayır (güncel)")")
        let work = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-guncelleme-sinama-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: work) }
        switch await prepare(update, in: work, sameSignatureAs: installed) {
        case .failure(let problem): print("✗ \(problem.text)"); return 1
        case .success: print("✓ indirildi, SHA-256 tuttu, imza geçerli ve kurulu Gözcü ile aynı imza (kurulmadı)"); return 0
        }
    }

    /// `Gozcu --guncelleme-tam-sinama`: bu KOPYAYI (Applications dışında olmalı) yayımlanan son sürüme sessizce günceller:
    /// denetle → arka planda indir ve doğrula → boş an kuralı → paketi değiştir. Yeni kopya açılmaz.
    static func fullCheck() async -> Int32 {
        let app = Bundle.main.bundleURL
        guard shared.canInstall, !app.path.hasPrefix("/Applications") else { print("✗ geçici klasördeki bir kopyada çalıştır"); return 1 }
        let message = await shared.check(manual: false)
        print("\(currentVersion) → \(message)")
        guard let ready = shared.ready else { print("✗ arka planda hazırlanmadı"); return 1 }
        print("✓ düğmesiz indi ve doğrulandı (\(ready.update.version)); kurulum boş anı bekliyor, düğme görünür mü: \(shared.needsClick ? "evet" : "hayır")")
        shared.reopens = false
        shared.quit = { print("✓ kurulum başladı, uygulama kapanıyor"); exit(0) }
        let problem = await shared.installQuietly()
        print("✗ \(problem ?? "kurulum başlamadı")")
        return 1
    }

    nonisolated static func designatedRequirement(_ path: String) -> String? {
        let result = run("/usr/bin/codesign", ["-d", "-r-", path])
        return result.output.split(separator: "\n").first { $0.hasPrefix("designated =>") }.map(String.init)
    }

    nonisolated static func run(_ tool: String, _ arguments: [String]) -> (status: Int32, output: String) {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: tool)
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = pipe
        do { try process.run() } catch { return (-1, "") }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return (process.terminationStatus, String(decoding: data, as: UTF8.self))
    }
}
