import AppKit
import ApplicationServices

/// Ferdium Masası'nın erişilebilirlik yardımcıları: okuma, pencere taşıma / öne alma / küçültme.
/// Tüm çağrılar kısa zaman aşımlıdır; asılı bir uygulama masayı kilitlemez.
enum MasaAX {
    static func uygulama(_ pid: pid_t, zamanAsimi: Float = 0.4) -> AXUIElement {
        let oge = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(oge, zamanAsimi)
        return oge
    }

    static func deger(_ oge: AXUIElement, _ ad: String) -> AnyObject? {
        var sonuc: AnyObject?
        return AXUIElementCopyAttributeValue(oge, ad as CFString, &sonuc) == .success ? sonuc : nil
    }

    static func metin(_ oge: AXUIElement, _ ad: String) -> String? { deger(oge, ad) as? String }

    static func cocuklar(_ oge: AXUIElement) -> [AXUIElement] { (deger(oge, kAXChildrenAttribute) as? [AXUIElement]) ?? [] }

    static func pencereler(_ uygulama: AXUIElement) -> [AXUIElement] {
        (deger(uygulama, kAXWindowsAttribute) as? [AXUIElement]) ?? []
    }

    static func odakPencere(_ uygulama: AXUIElement) -> AXUIElement? {
        guard let oge = deger(uygulama, kAXFocusedWindowAttribute), CFGetTypeID(oge) == AXUIElementGetTypeID() else { return nil }
        return (oge as! AXUIElement)
    }

    static func konum(_ oge: AXUIElement) -> CGPoint? {
        guard let deger = deger(oge, kAXPositionAttribute), CFGetTypeID(deger) == AXValueGetTypeID() else { return nil }
        var nokta = CGPoint.zero
        return AXValueGetValue(deger as! AXValue, .cgPoint, &nokta) ? nokta : nil
    }

    static func cerceve(_ oge: AXUIElement) -> CGRect? {
        guard let nokta = konum(oge), let deger = deger(oge, kAXSizeAttribute), CFGetTypeID(deger) == AXValueGetTypeID() else { return nil }
        var boyut = CGSize.zero
        return AXValueGetValue(deger as! AXValue, .cgSize, &boyut) ? CGRect(origin: nokta, size: boyut) : nil
    }

    /// Pencereyi verilen yere koyar. Ekranlar arası taşımada boyut eski ekrana göre kırpılabildiği için
    /// konum → boyut → konum sırası kullanılır.
    @discardableResult
    static func yerlestir(_ pencere: AXUIElement, _ hedef: CGRect) -> Bool {
        var nokta = hedef.origin
        var boyut = hedef.size
        guard let konumDegeri = AXValueCreate(.cgPoint, &nokta), let boyutDegeri = AXValueCreate(.cgSize, &boyut) else { return false }
        let a = AXUIElementSetAttributeValue(pencere, kAXPositionAttribute as CFString, konumDegeri)
        let b = AXUIElementSetAttributeValue(pencere, kAXSizeAttribute as CFString, boyutDegeri)
        let c = AXUIElementSetAttributeValue(pencere, kAXPositionAttribute as CFString, konumDegeri)
        return a == .success && b == .success && c == .success
    }

    /// Pencereyi uygulamayı etkinleştirmeden öne alır (klavye olduğu yerde kalır).
    @discardableResult
    static func onegetir(_ pencere: AXUIElement) -> AXError {
        AXUIElementPerformAction(pencere, kAXRaiseAction as CFString)
    }

    static func kucukMu(_ pencere: AXUIElement) -> Bool { (deger(pencere, kAXMinimizedAttribute) as? Bool) ?? false }

    @discardableResult
    static func kucult(_ pencere: AXUIElement, _ evet: Bool) -> Bool {
        guard kucukMu(pencere) != evet else { return true }
        return AXUIElementSetAttributeValue(pencere, kAXMinimizedAttribute as CFString,
                                            (evet ? kCFBooleanTrue : kCFBooleanFalse)!) == .success
    }

    /// Öğe hâlâ yaşıyor mu (pencere kapanınca öğe geçersizleşir).
    static func gecerli(_ oge: AXUIElement?) -> Bool {
        guard let oge else { return false }
        return metin(oge, kAXRoleAttribute) != nil
    }

    static func ayni(_ a: AXUIElement?, _ b: AXUIElement?) -> Bool {
        guard let a, let b else { return false }
        return CFEqual(a, b)
    }

    /// Electron (Ferdium) web içeriğini ancak bu bayrakla erişilebilirliğe açar (Payda okuyucusu da aynısını yapar).
    static func electronAc(_ uygulama: AXUIElement) {
        AXUIElementSetAttributeValue(uygulama, "AXManualAccessibility" as CFString, kCFBooleanTrue)
    }
}
