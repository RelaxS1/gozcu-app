import AppKit
import GozcuCore

/// Ferdium'daki Telegram bildirim düzeltmesini yerinde tutar (Ferdium tarifi güncelleyip silerse geri yazar).
@MainActor
final class FerdiumFixer: ObservableObject {
    static let shared = FerdiumFixer()
    static let settingKey = "ferdiumTelegramBildirimi"
    static let bundleID = "org.ferdium.ferdium-app"

    @Published private(set) var statusText = ""
    var notify: ((_ id: String, _ title: String, _ body: String) -> Void)?
    private var timer: Timer?
    private var checking = false

    var enabled: Bool {
        get { UserDefaults.standard.object(forKey: Self.settingKey) as? Bool ?? true }
        set {
            objectWillChange.send()
            UserDefaults.standard.set(newValue, forKey: Self.settingKey)
            check()
        }
    }

    func start() {
        check()
        timer = Timer.scheduledTimer(withTimeInterval: 10 * 60, repeats: true) { _ in
            Task { @MainActor in FerdiumFixer.shared.check() }
        }
        timer?.tolerance = 60
    }

    /// Veri klasörü bir diske bağlanmışsa ve disk takılı değilse Ferdium "Chromium" klasörüne düşüyor: ikisine de bakılır.
    nonisolated static var recipes: [URL] {
        let support = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support")
        return ["Ferdium", "Chromium"].map { support.appendingPathComponent("\($0)/recipes/telegram") }
    }

    func check() {
        guard !checking else { return }
        checking = true
        let enabled = enabled
        Task {
            // Klasör harici diskte olabilir: arayüz beklemesin.
            let results = await Task.detached { Self.recipes.map { FerdiumTelegramFix.apply(to: $0, enabled: enabled) } }.value
            checking = false
            show(results.filter { $0 != .noTelegram })
            if self.enabled != enabled { check() }
        }
    }

    private func show(_ results: [FerdiumTelegramFix.Status]) {
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: Self.bundleID).first
        if results.contains(.written) {
            Raporlayici.shared.gunluk("ferdium", "Telegram bildirim düzeltmesi yazıldı")
            if running != nil {
                notify?("gozcu-ferdium-telegram", "Ferdium’da Telegram bildirimi düzeltildi", "Çalışması için Ferdium’u bir kez kapatıp aç.")
            }
        }
        statusText = Self.describe(results, needsRestart: results.contains(.written) || (running.map(Self.openedBeforeFix) ?? false))
    }

    private static func openedBeforeFix(_ app: NSRunningApplication) -> Bool {
        guard let launched = app.launchDate else { return false }
        return recipes.contains {
            let date = try? FileManager.default.attributesOfItem(atPath: $0.appendingPathComponent("user.js").path)[.modificationDate] as? Date
            return date.map { $0 > launched } ?? false
        }
    }

    static func describe(_ results: [FerdiumTelegramFix.Status], needsRestart: Bool) -> String {
        for case .failed(let problem) in results { return "Yazılamadı: \(problem)" }
        if results.isEmpty { return "Ferdium’da Telegram bulunamadı." }
        if results.contains(.ownScript) { return "Telegram servisinde kendi user.js dosyan var; Gözcü ona dokunmadı." }
        if results.contains(.installed) || results.contains(.written) {
            return needsRestart ? "Kuruldu. Çalışması için Ferdium’u bir kez kapatıp aç." : "Kurulu."
        }
        return results.contains(.notNeeded) ? "Ferdium artık bunu kendisi yapıyor." : "Kapalı."
    }
}
