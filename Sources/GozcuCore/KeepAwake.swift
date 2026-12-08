import Combine
import Foundation
import IOKit.pwr_mgt

/// "Sürekli açık": Mac boşta kalınca uyumasın. Ekran kararabilir, ekran koruyucu açılabilir;
/// arka plandaki işler (ör. kripto botu) durmaz. macOS'un kendi uyku engeli (IOPMAssertion) kullanılır:
/// sistem ayarı değişmez, Gözcü kapanınca engel kendiliğinden kalkar. Seçim hatırlanır.
public final class KeepAwake: ObservableObject {
    public static let shared = KeepAwake()
    public static let defaultsKey = "surekliAcik"
    public static let assertionName = "Gözcü: Sürekli açık (Mac uyumasın)"

    private let defaults: UserDefaults
    private var assertionID: IOPMAssertionID = 0
    @Published public private(set) var isOn = false

    public init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
    }

    /// Kullanıcının son seçimi (ilk kurulumda kapalı).
    public var savedChoice: Bool { defaults.bool(forKey: Self.defaultsKey) }

    /// Açılışta son seçimi uygular.
    @discardableResult
    public func restore() -> Bool { set(savedChoice, remember: false) }

    /// Engeli açar/kapatır. Sistem engeli kabul etmezse false döner ve durum değişmez.
    @discardableResult
    public func set(_ on: Bool, remember: Bool = true) -> Bool {
        if on != isOn {
            if on {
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
            isOn = on
        }
        if remember { defaults.set(on, forKey: Self.defaultsKey) }
        return true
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
