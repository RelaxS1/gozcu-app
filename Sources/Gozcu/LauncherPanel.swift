import AppKit

final class LauncherPanel: NSPanel {
    var onCancel: (() -> Void)?
    var onNumber: ((Int) -> Void)?
    var onReveal: (() -> Void)?
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        if flags.contains(.command), !flags.contains(.control), !flags.contains(.option) {
            if event.keyCode == 36 { onReveal?(); return true }
            if let text = event.charactersIgnoringModifiers, let number = Int(text), (1...9).contains(number) {
                onNumber?(number - 1)
                return true
            }
        }
        return super.performKeyEquivalent(with: event)
    }
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { true }
    override func cancelOperation(_ sender: Any?) { onCancel?() }
}
