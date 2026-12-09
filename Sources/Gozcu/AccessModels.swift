import Foundation

/// Erişim yardımcısının `status --json` çıktısı. Eski yardımcı (2.x) `targets` alanını yazmaz.
struct AccessStatus: Decodable {
    let version: String
    let installed: Bool
    let enabled: Bool
    let serviceRunning: Bool
    let engineInstalled: Bool
    let proxyRunning: Bool
    let robloxInstalled: Bool
    let robloxRunning: Bool
    let robloxProxied: Bool
    let lastError: String?
    let migrationPending: Bool?
    let activeVersion: String?
    let pendingUpdateVersion: String?
    /// Yardımcı 3.1+: Roblox'un kendi güncelleyicisi Türkiye'de bağlanamadığı için güncellemeyi bekçi yapar.
    let robloxUpdate: String?
    let targets: [AccessTargetStatus]?
}

/// Seçilen bir uygulamanın canlı durumu.
struct AccessTargetStatus: Decodable, Identifiable, Equatable {
    let bundleID: String
    let name: String
    let kind: String
    let installed: Bool
    let running: Bool
    let proxied: Bool
    let connected: Bool
    let needsRestart: Bool

    var id: String { bundleID }
}

/// Kullanıcının seçtiği uygulama (yardımcının settings.json'undaki `targets` öğesi).
struct AccessTarget: Codable, Identifiable, Equatable {
    var bundleID: String
    var name: String
    var bundlePath: String
    var kind: String

    var id: String { bundleID }

    var kindTitle: String {
        switch kind {
        case "roblox": return "Roblox"
        case "chromium": return "Chromium/Electron"
        default: return "Ortam değişkeni"
        }
    }
}
