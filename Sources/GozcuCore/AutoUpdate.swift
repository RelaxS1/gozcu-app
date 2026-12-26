import Foundation

/// Güncelleme arka planda, tıklatmadan kurulur (sahip 2026-12-25: "otomatik arkaplanda sessiz kurulum yapsın, her seferinde
/// güncellemek zorunda olmak sıkıcı"). Paket önceden iner ve doğrulanır; Gözcü ancak kullanıcı bir işin ortasında değilken
/// kapanıp yenisi açılır. (Windows: Gozcu.Core/AutoUpdate.cs ile aynı kurallar.)
public enum AutoUpdate {
    public static let checkEvery: TimeInterval = 20 * 60
    public static let maxAttempts = 2
    static let retryAfter: TimeInterval = 6 * 3600

    /// - Parameters:
    ///   - waited: Paket hazır olduğundan beri geçen saniye.
    ///   - idle: Klavye/fareye son dokunuştan beri geçen saniye.
    ///   - busy: Form, kayıt, video, oto tıklama ya da Gözcü penceresi açık.
    public static func mayInstall(waited: TimeInterval, idle: TimeInterval, busy: Bool) -> Bool {
        // Açık unutulmuş bir pencere güncellemeyi sonsuza dek durduramaz.
        if busy { return waited >= 2 * 3600 && idle >= 10 * 60 }
        if idle >= 60 { return true }
        if waited >= 15 * 60, idle >= 5 { return true }
        return waited >= 3600
    }

    /// Menü çubuğu simgesi (üst katman, ~30 pt) oyun penceresi değildir.
    public static func isGameWindow(layer: Int, width: Double, height: Double) -> Bool { layer == 0 && width >= 200 && height >= 150 }

    /// Bu Mac'te kurulamayan pakette Gözcü kapanıp açılma döngüsüne girmesin: aynı sürüm 6 saatte en çok iki kez denenir.
    public struct Attempts: Codable, Equatable, Sendable {
        public var version: String?
        public var count = 0
        public var at = Date.distantPast

        public init() {}

        public func allows(_ candidate: String, now: Date) -> Bool {
            candidate != version || count < AutoUpdate.maxAttempts || now.timeIntervalSince(at) >= AutoUpdate.retryAfter || at > now
        }

        public mutating func begin(_ candidate: String, now: Date) -> Bool {
            guard allows(candidate, now: now) else { return false }
            count = candidate == version && count < AutoUpdate.maxAttempts ? count + 1 : 1
            version = candidate
            at = now
            return true
        }
    }
}
