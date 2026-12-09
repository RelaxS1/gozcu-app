import AppKit
import CryptoKit
import GozcuCore
import SwiftUI

/// Açılışta ve uygulama çalışırken GitHub'daki kararlı Mac sürümünü denetler. İndirme, kullanıcı
/// güncellemeyi seçtiğinde başlar. Mevcut paket yalnız bütünlük ve imza doğrulamasından sonra değiştirilir.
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

    /// Arayüz (kart, ana pencere) bunu izler: yeni sürüm varken turuncu "Güncelle" düğmesi görünür.
    @Published private(set) var available: ReleaseUpdate?
    @Published private(set) var busy = false
    var onChange: (() -> Void)?
    /// Bildirim gönderici (Payda köprüsünün bildirimi; izin bir kez sorulur).
    var notify: ((_ id: String, _ title: String, _ body: String) -> Void)?
    private var timer: Timer?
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
        timer = Timer.scheduledTimer(withTimeInterval: 6 * 3600, repeats: true) { _ in
            Task { @MainActor in await Updater.shared.check(manual: false) }
        }
        timer?.tolerance = 60
    }

    @discardableResult
    func check(manual: Bool) async -> String {
        switch await verify() {
        case .updateRequired(let found):
            if manual || notifiedVersion != found.version {
                notifiedVersion = found.version
                notify?("gozcu-guncelleme-\(found.version)", "Gözcü \(found.version) hazır",
                        "Güncellemek için bu bildirime tıkla (ya da menü çubuğundaki Gözcü simgesine sağ tıkla → Güncelle).")
            }
            return "Yeni sürüm var: \(found.version)"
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
    func install() async -> String? {
        guard let update = available, !busy else { return nil }
        guard canInstall else { return "Bu kopya paketlenmiş uygulama değil; güncellenemez." }
        let destination = Bundle.main.bundleURL
        guard FileManager.default.isWritableFile(atPath: destination.deletingLastPathComponent().path) else {
            return "\(destination.deletingLastPathComponent().path) klasörüne yazılamıyor. Kurulum komutunu Terminal’de çalıştır."
        }
        busy = true
        onChange?()
        defer { busy = false; onChange?() }
        let work = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-guncelleme-\(UUID().uuidString)")
        var handedOff = false
        defer { if !handedOff { try? FileManager.default.removeItem(at: work) } }
        do {
            let newApp: URL
            switch await Self.prepare(update, in: work, sameSignatureAs: destination) {
            case .failure(let problem): return problem.text
            case .success(let app): newApp = app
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
            if /bin/mv "$destination" "$staging/Onceki.app"; then
              if /bin/mv "$staging/Gozcu.app" "$destination"; then
                /bin/rm -rf "$staging"
              elif /bin/mv "$staging/Onceki.app" "$destination"; then
                /bin/rm -rf "$staging"
              else
                /usr/bin/open "$staging/Onceki.app" --args --arka-planda
                exit 1
              fi
            else
              /bin/rm -rf "$staging"
            fi
            /usr/bin/open "$destination" --args --arka-planda
            /bin/rm -rf "$work"
            """#.write(to: script, atomically: true, encoding: .utf8)
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/bash")
            process.arguments = [script.path, String(getpid()), destination.path, staging.path, work.path]
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            try process.run()
            handedOff = true
            NSApp.terminate(nil)
            return nil
        } catch {
            return "Güncelleme başarısız: \(error.localizedDescription)"
        }
    }

    /// Yalnız `--payda-form-onizleme`: düğmenin çizimi için sahte "yeni sürüm" (ağ yok, kurulmaz).
    func showPreviewUpdate(version: String) {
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
