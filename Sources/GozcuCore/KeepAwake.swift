import Combine
import CoreGraphics
import Foundation
import IOKit.pwr_mgt

/// Sürekli açık modunda izlenen uygulama: bu uygulama çalıştıkça Mac uyumaz.
public struct WatchedApp: Codable, Equatable, Identifiable, Sendable {
    public var bundleID: String
    public var name: String
    public var path: String
    public var id: String { bundleID }

    public init(bundleID: String, name: String, path: String) {
        self.bundleID = bundleID
        self.name = name
        self.path = path
    }
}

/// "Sürekli açık": Mac boşta kalınca uyumasın. Ekran kararabilir; arka plandaki işler (ör. kripto
/// botu) durmaz. macOS'un kendi uyku engeli (IOPMAssertion) kullanılır: sistem ayarı değişmez,
/// Gözcü kapanınca engel kendiliğinden kalkar.
///
/// Engel iki yoldan açılır: elle anahtar (`isOn`) ya da listedeki bir uygulamanın çalışması
/// (`runningWatched`); biri yeterli (`isActive`). İstenirse Mac boştayken fare her 10 dakikada
/// bir 1 nokta kıpırdatılır (ekran koruyucu/kilit de gelmez). Seçimler hatırlanır.
public final class KeepAwake: ObservableObject {
    public static let shared = KeepAwake()
    public static let defaultsKey = "surekliAcik"
    public static let appsKey = "surekliAcikUygulamalar"
    public static let jiggleKey = "surekliAcikFare"
    public static let assertionName = "Gözcü: Sürekli açık (Mac uyumasın)"
    /// Fare kıpırdatma aralığı: Mac bu kadar süre boşta kalınca bir kez kıpırdatılır.
    public static let jiggleInterval: TimeInterval = 600

    private let defaults: UserDefaults
    private var assertionID: IOPMAssertionID = 0
    private var activityID: IOPMAssertionID = 0
    private var runningBundleIDs: Set<String> = []
    private var jiggleTimer: Timer?

    /// Elle anahtar.
    @Published public private(set) var isOn = false
    /// Bu uygulamalar açıkken de Mac uyumaz.
    @Published public private(set) var apps: [WatchedApp] = []
    /// Listede olup şu an çalışanlar.
    @Published public private(set) var runningWatched: [WatchedApp] = []
    /// Mac boştayken fare 10 dakikada bir kıpırdatılsın mı.
    @Published public private(set) var jiggle = false
    /// macOS engeli şu an tutuluyor mu.
    @Published public private(set) var isActive = false
    /// Son fare kıpırdatma zamanı (bilgi için).
    @Published public private(set) var lastJiggle: Date?

    /// Gerçek fare hareketi. Testler bunu sahtesiyle değiştirir (imleci oynatmasın diye).
    public var moveMouse: () -> Void = KeepAwake.nudgeCursor
    /// Mac kaç saniyedir boşta (klavye/fare yok).
    public var idleSeconds: () -> TimeInterval = KeepAwake.systemIdleSeconds

    public init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        if let data = defaults.data(forKey: Self.appsKey),
           let saved = try? JSONDecoder().decode([WatchedApp].self, from: data) {
            apps = saved
        }
        jiggle = defaults.bool(forKey: Self.jiggleKey)
    }

    /// Kullanıcının son seçimi (ilk kurulumda kapalı).
    public var savedChoice: Bool { defaults.bool(forKey: Self.defaultsKey) }

    /// Engeli açan sebep, insan diliyle.
    public var reason: String {
        var parts: [String] = []
        if isOn { parts.append("anahtar açık") }
        if !runningWatched.isEmpty {
            parts.append(runningWatched.map(\.name).joined(separator: ", ") + " çalışıyor")
        }
        return parts.joined(separator: " · ")
    }

    /// Açılışta son seçimi uygular.
    @discardableResult
    public func restore() -> Bool { set(savedChoice, remember: false) }

    /// Elle anahtarı açar/kapatır. Sistem engeli kabul etmezse false döner ve durum değişmez.
    @discardableResult
    public func set(_ on: Bool, remember: Bool = true) -> Bool {
        let before = isOn
        isOn = on
        guard apply() else {
            isOn = before
            return false
        }
        if remember { defaults.set(on, forKey: Self.defaultsKey) }
        return true
    }

    // MARK: Uygulama listesi

    public func addApp(_ app: WatchedApp) {
        guard !app.bundleID.isEmpty, !apps.contains(where: { $0.bundleID == app.bundleID }) else { return }
        apps.append(app)
        saveApps()
    }

    public func removeApp(bundleID: String) {
        apps.removeAll { $0.bundleID == bundleID }
        saveApps()
    }

    /// Çalışan uygulamaların paket kimlikleri (Gözcü NSWorkspace'ten bildirir).
    public func updateRunning(_ bundleIDs: Set<String>) {
        runningBundleIDs = bundleIDs
        recomputeRunning()
    }

    private func saveApps() {
        if let data = try? JSONEncoder().encode(apps) { defaults.set(data, forKey: Self.appsKey) }
        recomputeRunning()
    }

    private func recomputeRunning() {
        let now = apps.filter { runningBundleIDs.contains($0.bundleID) }
        if now != runningWatched { runningWatched = now }
        apply()
    }

    // MARK: Fare

    public func setJiggle(_ on: Bool) {
        jiggle = on
        defaults.set(on, forKey: Self.jiggleKey)
        apply()
    }

    /// Kıpırdatma zamanı mı: engel açık, seçenek açık ve Mac en az 10 dakikadır boşta.
    public static func shouldJiggle(active: Bool, enabled: Bool, idle: TimeInterval) -> Bool {
        active && enabled && idle >= jiggleInterval
    }

    /// Zamanlayıcının her turda çağırdığı kontrol (testler doğrudan çağırır).
    @discardableResult
    public func jiggleIfIdle() -> Bool {
        guard Self.shouldJiggle(active: isActive, enabled: jiggle, idle: idleSeconds()) else { return false }
        declareUserActivity()
        moveMouse()
        lastJiggle = Date()
        return true
    }

    // MARK: macOS engeli

    /// Engeli istenen duruma getirir. Engel kurulamazsa false.
    @discardableResult
    private func apply() -> Bool {
        let want = isOn || !runningWatched.isEmpty
        if want != (assertionID != 0) {
            if want {
                var id: IOPMAssertionID = 0
                let result = IOPMAssertionCreateWithName("PreventUserIdleSystemSleep" as CFString,
                                                         IOPMAssertionLevel(kIOPMAssertionLevelOn),
                                                         Self.assertionName as CFString, &id)
                guard result == kIOReturnSuccess else { return false }
                assertionID = id
            } else {
                IOPMAssertionRelease(assertionID)
                assertionID = 0
            }
        }
        if isActive != want { isActive = want }
        let needTimer = want && jiggle
        if needTimer, jiggleTimer == nil {
            let timer = Timer(timeInterval: 60, repeats: true) { [weak self] _ in self?.jiggleIfIdle() }
            RunLoop.main.add(timer, forMode: .common)
            jiggleTimer = timer
        } else if !needTimer, let timer = jiggleTimer {
            timer.invalidate()
            jiggleTimer = nil
        }
        return true
    }

    /// "Kullanıcı burada" bildirimi: ekran kararmasını ve ekran koruyucuyu da geciktirir.
    private func declareUserActivity() {
        IOPMAssertionDeclareUserActivity("Gözcü: Sürekli açık (fare)" as CFString,
                                         kIOPMUserActiveLocal, &activityID)
    }

    /// İmleci 1 nokta oynatıp geri koyar (gözle fark edilmez).
    public static func nudgeCursor() {
        guard let here = CGEvent(source: nil)?.location else { return }
        let source = CGEventSource(stateID: .hidSystemState)
        for point in [CGPoint(x: here.x + 1, y: here.y), here] {
            CGEvent(mouseEventSource: source, mouseType: .mouseMoved, mouseCursorPosition: point,
                    mouseButton: .left)?.post(tap: .cghidEventTap)
        }
    }

    public static func systemIdleSeconds() -> TimeInterval {
        CGEventSource.secondsSinceLastEventType(.combinedSessionState,
                                                eventType: CGEventType(rawValue: ~0)!)
    }

    /// macOS bu süreç adına engeli gerçekten kayıtlı görüyor mu (doğrulama için).
    public static func systemSeesAssertion(pid: Int32 = getpid()) -> Bool {
        var raw: Unmanaged<CFDictionary>?
        guard IOPMCopyAssertionsByProcess(&raw) == kIOReturnSuccess,
              let all = raw?.takeRetainedValue() as? [NSNumber: [[String: Any]]],
              let mine = all[NSNumber(value: pid)] else { return false }
        return mine.contains { ($0["AssertName"] as? String) == assertionName }
    }
}
