import AppKit
import ApplicationServices
import Carbon.HIToolbox
import GozcuCore

/// ⌃V: seçili metni Almanca cümle kurallarına göre düzeltir.
///
/// 1) Erişilebilirlik (AX): seçimi okur, yerine yazar ve yazının gerçekten uygulandığını geri
///    okuyarak doğrular. Pano dokunulmaz.
/// 2) AX seçimi vermezse ya da yazma etkisiz kalırsa (WhatsApp gibi Catalyst/web uygulamaları)
///    ⌘C / ⌘V ile panodan geçirir; panodaki tüm öğeler (resim dahil) sonunda geri konur.
///
/// Sentetik ⌘C/⌘V göndermeden önce kullanıcının ⌃ tuşunu bırakması beklenir; aksi halde hedef
/// uygulama olayı ⌃⌘C olarak görür ve kopyalama olmaz.
///
/// Tanı günlüğü: ~/Library/Logs/Gozcu-cumle.log (metin içeriği yazılmaz, yalnız uzunluk ve sonuç).
@MainActor
enum SentenceSelectionFixer {
    private static let logURL = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Logs/Gozcu-cumle.log")

    static func run() {
        let front = NSWorkspace.shared.frontmostApplication
        log("⌃V basıldı — ön uygulama: \(front?.bundleIdentifier ?? "?") (pid \(front?.processIdentifier ?? 0))")
        guard AXIsProcessTrusted() else {
            log("  Erişilebilirlik izni yok — işlem yapılmadı")
            return
        }
        switch fixViaAccessibility(pid: front?.processIdentifier) {
        case .done:
            log("  sonuç: AX ile düzeltildi")
        case .nothingToChange:
            log("  sonuç: metin zaten kurala uygun")
        case .unavailable(let reason, let expected):
            log("  AX kullanılamadı (\(reason)) → pano yolu")
            fixViaClipboard(lateAXResult: expected)
        }
    }

    // MARK: - Erişilebilirlik yolu

    /// `expected`: AX yazması denendi ama doğrulanamadıysa, yazılmaya çalışılan metin. Yazma geç
    /// uygulanırsa pano yolu bu metni kopyalar; o zaman ikinci kez düzeltilmemelidir.
    private enum AXOutcome { case done, nothingToChange, unavailable(String, expected: String? = nil) }

    private static func fixViaAccessibility(pid: pid_t?) -> AXOutcome {
        let root = pid.map { AXUIElementCreateApplication($0) } ?? AXUIElementCreateSystemWide()
        var focusedRef: CFTypeRef?
        let focusResult = AXUIElementCopyAttributeValue(root, kAXFocusedUIElementAttribute as CFString, &focusedRef)
        guard focusResult == .success, let focusedRef, CFGetTypeID(focusedRef) == AXUIElementGetTypeID() else {
            return .unavailable("odak öğesi yok, hata \(focusResult.rawValue)")
        }
        let element = focusedRef as! AXUIElement
        let role = stringAttribute(element, kAXRoleAttribute) ?? "?"

        guard let selected = stringAttribute(element, kAXSelectedTextAttribute) else {
            return .unavailable("rol \(role), seçili metin okunamadı")
        }
        guard !selected.isEmpty else { return .unavailable("rol \(role), seçim boş") }

        let fixed = GermanSentenceFormatter.format(selected)
        if fixed == selected { return .nothingToChange }

        let before = stringAttribute(element, kAXValueAttribute)
        let setResult = AXUIElementSetAttributeValue(element, kAXSelectedTextAttribute as CFString, fixed as CFTypeRef)
        guard setResult == .success else { return .unavailable("rol \(role), yazma hatası \(setResult.rawValue)") }

        // Bazı uygulamalar "başarılı" deyip metni değiştirmez. Değeri geri okuyup doğrula; web
        // içeriği güncellemeyi geç yansıtabildiği için kısa süre yokla.
        if before != nil {
            let deadline = Date().addingTimeInterval(0.3)
            repeat {
                RunLoop.current.run(until: Date().addingTimeInterval(0.03))
                if let after = stringAttribute(element, kAXValueAttribute), after != before {
                    log("  AX: rol \(role), seçim \(selected.count) → \(fixed.count) karakter")
                    return .done
                }
            } while Date() < deadline
            return .unavailable("rol \(role), yazma etkisiz kaldı", expected: fixed)
        }
        // Değer okunamıyorsa seçimi geri oku: yazılan metin seçili kalmış ya da seçim boşalmış olmalı.
        let selectionAfter = stringAttribute(element, kAXSelectedTextAttribute)
        if selectionAfter == selected {
            return .unavailable("rol \(role), yazma etkisiz kaldı (seçim aynı)", expected: fixed)
        }
        log("  AX: rol \(role), seçim \(selected.count) → \(fixed.count) karakter (değer okunamadı)")
        return .done
    }

    private static func stringAttribute(_ element: AXUIElement, _ name: String) -> String? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success else { return nil }
        return value as? String
    }

    // MARK: - Pano yolu

    private static func fixViaClipboard(lateAXResult: String? = nil) {
        waitForModifierRelease()

        let pasteboard = NSPasteboard.general
        let saved = SyntheticInput.snapshot(pasteboard)
        let changeCount = pasteboard.changeCount

        SyntheticInput.command(CGKeyCode(kVK_ANSI_C))
        guard waitForChange(of: pasteboard, from: changeCount, timeout: 1.0) else {
            log("  pano: ⌘C sonrası pano değişmedi (seçim yok ya da uygulama kopyalamadı)")
            SyntheticInput.restore(saved, to: pasteboard)
            return
        }
        guard let selected = pasteboard.string(forType: .string), !selected.isEmpty else {
            log("  pano: kopyalanan içerik metin değil")
            SyntheticInput.restore(saved, to: pasteboard)
            return
        }

        if let lateAXResult, selected == lateAXResult {
            log("  sonuç: AX yazması geç uygulanmış, metin zaten düzeltilmiş")
            SyntheticInput.restore(saved, to: pasteboard)
            return
        }
        let fixed = GermanSentenceFormatter.format(selected)
        if fixed == selected {
            log("  sonuç: metin zaten kurala uygun (pano)")
            SyntheticInput.restore(saved, to: pasteboard)
            return
        }
        pasteboard.clearContents()
        pasteboard.setString(fixed, forType: .string)
        SyntheticInput.command(CGKeyCode(kVK_ANSI_V))

        // Hedef uygulamanın yapıştırmayı okuması için bekle, sonra eski panoyu geri koy.
        RunLoop.current.run(until: Date().addingTimeInterval(0.5))
        SyntheticInput.restore(saved, to: pasteboard)
        log("  sonuç: pano ile düzeltildi (\(selected.count) → \(fixed.count) karakter)")
    }

    private static func waitForModifierRelease() {
        if !SyntheticInput.waitForModifierRelease() {
            log("  değiştirici tuş 1,5 sn içinde bırakılmadı, yine de devam")
        }
    }

    private static func waitForChange(of pasteboard: NSPasteboard, from changeCount: Int, timeout: TimeInterval) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while pasteboard.changeCount == changeCount, Date() < deadline {
            RunLoop.current.run(until: Date().addingTimeInterval(0.02))
        }
        return pasteboard.changeCount != changeCount
    }

    // MARK: - Günlük

    private static func log(_ line: String) {
        Raporlayici.shared.gunluk("cumle", line)
        let stamp = ISO8601DateFormatter().string(from: Date())
        let data = Data("\(stamp) \(line)\n".utf8)
        if let handle = try? FileHandle(forWritingTo: logURL) {
            handle.seekToEndOfFile()
            handle.write(data)
            try? handle.close()
        } else {
            try? data.write(to: logURL)
        }
    }
}
