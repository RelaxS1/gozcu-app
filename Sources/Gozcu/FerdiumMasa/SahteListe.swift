import AppKit

/// Erişilebilirlikte AXList olarak görünen kenar çubuğu; çocukları DOM sırasıyla: ad, ardından (varsa) rozeti.
final class SahteListe: NSView {
    override var isFlipped: Bool { true }
    private var sirali: [Any] = []

    func yenile() {
        let etiketler = subviews.compactMap { $0 as? NSTextField }
        func rozetMi(_ e: NSTextField) -> Bool { Int(e.stringValue) != nil || e.stringValue == "•" }
        let adlar = etiketler.filter { !rozetMi($0) }.sorted { $0.frame.minY < $1.frame.minY }
        var sonuc: [Any] = []
        for ad in adlar {
            sonuc.append(ad)
            if let rozet = etiketler.first(where: { rozetMi($0) && abs($0.frame.minY + 36 - ad.frame.minY) < 1 }) {
                sonuc.append(rozet)
            }
        }
        sirali = sonuc
        NSAccessibility.post(element: self, notification: .layoutChanged)
    }

    override func isAccessibilityElement() -> Bool { true }
    override func accessibilityRole() -> NSAccessibility.Role? { .list }
    override func accessibilityChildren() -> [Any]? { sirali }
}
