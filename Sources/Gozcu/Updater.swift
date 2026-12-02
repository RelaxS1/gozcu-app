import AppKit
import CryptoKit
import GozcuCore
import SwiftUI

/// Yeni sürüm uyarısı: açılıştan 20 sn sonra ve 6 saatte bir GitHub'daki son sürüme bakar. Yeni Mac paketi varsa
/// bildirim gösterir; "Güncelle" paketi indirir, SHA-256 ve imzayı (kurulu Gözcü ile AYNI imza) doğrular, uygulamayı
/// kapatıp yenisini yerine koyar ve yeniden açar. Ağa yalnız bu sorgu ve indirme için çıkar.
@MainActor
final class Updater: ObservableObject {
    static let shared = Updater()
    static let assetPrefix = "Gozcu-Mac-"
    static let assetSuffix = ".zip"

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
        DispatchQueue.main.asyncAfter(deadline: .now() + 20) { Task { await self.check(manual: false) } }
        timer = Timer.scheduledTimer(withTimeInterval: 6 * 3600, repeats: true) { _ in
            Task { @MainActor in await Updater.shared.check(manual: false) }
        }
    }

    @discardableResult
    func check(manual: Bool) async -> String {
        var request = URLRequest(url: ReleaseUpdate.latestURL, timeoutInterval: 20)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        request.setValue("Gozcu-Guncelleme", forHTTPHeaderField: "User-Agent")
        guard let (data, response) = try? await URLSession.shared.data(for: request),
              (response as? HTTPURLResponse)?.statusCode == 200 else {
            return "Güncelleme sunucusuna ulaşılamadı."
        }
        let found = ReleaseUpdate.parse(data, assetPrefix: Self.assetPrefix, assetSuffix: Self.assetSuffix)
        if let found, ReleaseUpdate.isNewer(found.version, than: Self.currentVersion) {
            available = found
            onChange?()
            if manual || notifiedVersion != found.version {
                notifiedVersion = found.version
                notify?("gozcu-guncelleme-\(found.version)", "Gözcü \(found.version) hazır",
                        "Güncellemek için bu bildirime tıkla (ya da menü çubuğundaki Gözcü simgesine sağ tıkla → Güncelle).")
            }
            return "Yeni sürüm var: \(found.version)"
        }
        available = nil
        onChange?()
        return "Gözcü güncel (\(Self.currentVersion))."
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
        do {
            let work = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-guncelleme-\(UUID().uuidString)")
            let newApp: URL
            switch await Self.prepare(update, in: work, sameSignatureAs: destination) {
            case .failure(let problem): return problem.text
            case .success(let app): newApp = app
            }
            let script = work.appendingPathComponent("degistir.sh")
            try """
            #!/bin/bash
            while kill -0 \(getpid()) 2>/dev/null; do sleep 0.2; done
            DEST='\(destination.path)'
            rm -rf "$DEST.eski"
            if mv "$DEST" "$DEST.eski" && /usr/bin/ditto '\(newApp.path)' "$DEST"; then
              rm -rf "$DEST.eski"
            else
              rm -rf "$DEST"; mv "$DEST.eski" "$DEST"
            fi
            /usr/bin/open "$DEST" --args --arka-planda
            rm -rf '\(work.path)'
            """.write(to: script, atomically: true, encoding: .utf8)
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/bin/bash")
            process.arguments = [script.path]
            process.standardOutput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            try process.run()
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
            let alert = NSAlert()
            alert.messageText = "Güncellenemedi"
            alert.informativeText = problem
            NSApp.activate(ignoringOtherApps: true)
            alert.runModal()
        }
    }

    struct Problem: Error { let text: String }

    /// İndir → SHA-256 → aç → imza geçerli mi → kurulu uygulamayla AYNI imza mı. Kurulu uygulamaya dokunmaz.
    static func prepare(_ update: ReleaseUpdate, in work: URL, sameSignatureAs installed: URL) async -> Result<URL, Problem> {
        do {
            try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
            var request = URLRequest(url: update.downloadURL, timeoutInterval: 300)
            request.setValue("Gozcu-Guncelleme", forHTTPHeaderField: "User-Agent")
            let (downloaded, response) = try await URLSession.shared.download(for: request)
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { return .failure(Problem(text: "İndirme başarısız.")) }
            let zip = work.appendingPathComponent(update.assetName)
            try FileManager.default.moveItem(at: downloaded, to: zip)
            if let expected = update.sha256 {
                let actual = SHA256.hash(data: try Data(contentsOf: zip)).map { String(format: "%02x", $0) }.joined()
                guard actual == expected else { return .failure(Problem(text: "İndirilen dosya bozuk (SHA-256 tutmadı); kurulmadı.")) }
            }
            let unpacked = work.appendingPathComponent("paket")
            guard run("/usr/bin/ditto", ["-x", "-k", zip.path, unpacked.path]).status == 0 else { return .failure(Problem(text: "Paket açılamadı.")) }
            let newApp = unpacked.appendingPathComponent("Gozcu.app")
            guard FileManager.default.fileExists(atPath: newApp.path) else { return .failure(Problem(text: "Pakette Gozcu.app yok.")) }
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
        var request = URLRequest(url: ReleaseUpdate.latestURL, timeoutInterval: 20)
        request.setValue("Gozcu-Guncelleme", forHTTPHeaderField: "User-Agent")
        guard let (data, response) = try? await URLSession.shared.data(for: request), (response as? HTTPURLResponse)?.statusCode == 200,
              let update = ReleaseUpdate.parse(data, assetPrefix: assetPrefix, assetSuffix: assetSuffix) else {
            print("✗ son sürüm okunamadı ya da Mac paketi yok"); return 1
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

    static func designatedRequirement(_ path: String) -> String? {
        let result = run("/usr/bin/codesign", ["-d", "-r-", path])
        return result.output.split(separator: "\n").first { $0.hasPrefix("designated =>") }.map(String.init)
    }

    static func run(_ tool: String, _ arguments: [String]) -> (status: Int32, output: String) {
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
