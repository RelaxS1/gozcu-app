import AppKit
import Carbon.HIToolbox
import GozcuCore
import OtoTiklayiciKit

/// Dispatches input synchronously so a trigger can be suppressed before reaching the active app.
@MainActor
final class ToolInputMonitor {
    private let replies: ReadyReplies
    private let repeater: RepeaterController
    private var tap: CFMachPort?
    private var source: CFRunLoopSource?
    /// ⌃V (cümle düzeltme) basıldığında çağrılır; tuş olayı uygulamaya ulaşmadan yutulur.
    var onSentenceFix: (() -> Void)?

    /// ⌘ Boşluk / ⌃ Boşluk: Gözcü araması. Tuş olayı uygulamaya ulaşmadan yutulur.
    var onLauncher: (() -> Void)?
    /// Kullanıcının (Gözcü'nün üretmediği) her olayını görür; Payda sohbet ipuçları için.
    var observer: ((CGEventType, CGEvent) -> Void)?
    private static let shortcutLog = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Logs/Gozcu-kisayol.log")

    init(replies: ReadyReplies, repeater: RepeaterController) {
        self.replies = replies
        self.repeater = repeater
    }

    var isRunning: Bool {
        guard let tap, CFMachPortIsValid(tap) else { return false }
        return CGEvent.tapIsEnabled(tap: tap)
    }

    func update(accessibilityGranted: Bool) {
        guard accessibilityGranted else { stop(); return }
        if let tap, CFMachPortIsValid(tap) {
            if !isRunning {
                resetInputState()
                CGEvent.tapEnable(tap: tap, enable: true)
            }
            if isRunning { return }
        }
        stop()

        let events: [CGEventType] = [
            .keyDown, .keyUp, .leftMouseDown, .rightMouseDown,
            .otherMouseDown, .otherMouseUp, .otherMouseDragged
        ]
        let mask = events.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) }
        guard let tap = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: { _, type, event, info in
                guard let info else { return Unmanaged.passUnretained(event) }
                let monitor = Unmanaged<ToolInputMonitor>.fromOpaque(info).takeUnretainedValue()
                return MainActor.assumeIsolated {
                    monitor.consume(type, event: event) ? nil : Unmanaged.passUnretained(event)
                }
            },
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        ) else { return }

        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        self.tap = tap
        self.source = source
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: tap, enable: true)
    }

    func stop() {
        guard let tap else { return }
        if CFMachPortIsValid(tap) { CGEvent.tapEnable(tap: tap, enable: false) }
        if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        CFMachPortInvalidate(tap)
        self.tap = nil
        self.source = nil
        resetInputState()
    }

    private func resetInputState() {
        replies.resetInput()
        repeater.resetHostInput()
    }

    func consume(_ type: CGEventType, event: CGEvent) -> Bool {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            resetInputState()
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return false
        }

        if !SyntheticInput.isSynthetic(event) { observer?(type, event) }

        // Arama kısayolu. Değiştiricili her Boşluk basışı tanı için günlüğe yazılır (yalın Boşluk ve
        // diğer tuşlar yazılmaz).
        if type == .keyDown, !SyntheticInput.isSynthetic(event),
           event.getIntegerValueField(.keyboardEventKeycode) == LauncherHotkey.spaceKeyCode {
            let flags = event.flags.rawValue
            let front = NSWorkspace.shared.frontmostApplication?.bundleIdentifier
            let trigger = LauncherHotkey.trigger(keyCode: LauncherHotkey.spaceKeyCode, flags: flags, frontmostBundleID: front)
            let repeated = event.getIntegerValueField(.keyboardEventAutorepeat) != 0
            if LauncherHotkey.describe(flags: flags) != "yok", !repeated {
                Self.logShortcut("Boşluk + \(LauncherHotkey.describe(flags: flags)) (ham 0x\(String(flags, radix: 16))) ön: \(front ?? "?") → \(trigger.map { "arama açıldı (\($0.rawValue))" } ?? "dokunulmadı")")
            }
            if trigger != nil {
                if !repeated { onLauncher?() }
                return true
            }
        }

        // ⌃V: Almanca cümle düzeltme. Yalnız ⌃ (⌘/⌥/⇧ yok), yalnız ilk basış; terminaller hariç.
        if type == .keyDown, !SyntheticInput.isSynthetic(event) {
            let flags = event.flags
            let key = event.getIntegerValueField(.keyboardEventKeycode)
            if key == kVK_ANSI_V, flags.contains(.maskControl),
               !flags.contains(.maskCommand), !flags.contains(.maskAlternate), !flags.contains(.maskShift),
               !LauncherHotkey.terminalBundleIDs.contains(NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? ""),
               UserDefaults.standard.object(forKey: "noktalamaDuzelticiAcik") as? Bool ?? true {
                if event.getIntegerValueField(.keyboardEventAutorepeat) == 0 {
                    onSentenceFix?()
                }
                return true
            }
        }

        // OtoTıklayıcı önce: onun yuttuğu tetik tuşu hiçbir zaman yanıt kısayolunun parçası olmaz.
        if repeater.handleHostInput(type, event: event) {
            replies.resetInput()
            return true
        }
        return replies.handle(type, event: event)
    }

    private static func logShortcut(_ line: String) {
        Raporlayici.shared.gunluk("kisayol", line)
        let stamp = ISO8601DateFormatter().string(from: Date())
        let data = Data("\(stamp) \(line)\n".utf8)
        if let handle = try? FileHandle(forWritingTo: shortcutLog) {
            handle.seekToEndOfFile()
            handle.write(data)
            try? handle.close()
        } else {
            try? data.write(to: shortcutLog)
        }
    }
}
