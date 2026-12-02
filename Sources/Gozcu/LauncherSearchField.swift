import AppKit
import SwiftUI

/// A real field editor keeps arrow, Enter, Escape and editing commands consistent on macOS.
struct LauncherSearchField: NSViewRepresentable {
    @Binding var text: String
    let focusRequest: Int
    let onMove: (Int) -> Void
    let onSubmit: (Bool) -> Void
    let onCancel: () -> Void
    let onNumber: (Int) -> Void

    final class Field: NSTextField {
        var onNumber: ((Int) -> Void)?
        override func performKeyEquivalent(with event: NSEvent) -> Bool {
            let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
            if flags.contains(.command), !flags.contains(.option), !flags.contains(.control),
               let characters = event.charactersIgnoringModifiers, let number = Int(characters), (1...9).contains(number) {
                onNumber?(number - 1)
                return true
            }
            return super.performKeyEquivalent(with: event)
        }
    }

    final class Coordinator: NSObject, NSTextFieldDelegate {
        var parent: LauncherSearchField
        var lastFocus = -1
        init(_ parent: LauncherSearchField) { self.parent = parent }
        func controlTextDidChange(_ notification: Notification) {
            guard let field = notification.object as? NSTextField else { return }
            parent.text = field.stringValue
        }
        func control(_ control: NSControl, textView: NSTextView, doCommandBy command: Selector) -> Bool {
            switch NSStringFromSelector(command) {
            case "moveDown:": parent.onMove(1)
            case "moveUp:": parent.onMove(-1)
            case "insertNewline:": parent.onSubmit(NSApp.currentEvent?.modifierFlags.contains(.command) == true)
            case "cancelOperation:": parent.onCancel()
            default: return false
            }
            return true
        }
    }

    func makeCoordinator() -> Coordinator { Coordinator(self) }
    func makeNSView(context: Context) -> Field {
        let field = Field()
        field.delegate = context.coordinator
        field.isBordered = false
        field.drawsBackground = false
        field.focusRingType = .none
        field.font = .systemFont(ofSize: 25, weight: .regular)
        field.textColor = .labelColor
        field.placeholderString = "Uygulama ara…"
        field.isEditable = true
        field.isSelectable = true
        field.isBezeled = false
        field.cell?.usesSingleLineMode = true
        field.cell?.isScrollable = true
        field.setAccessibilityLabel("Gözcü arama")
        field.onNumber = onNumber
        return field
    }
    func updateNSView(_ field: Field, context: Context) {
        context.coordinator.parent = self
        field.onNumber = onNumber
        if field.stringValue != text { field.stringValue = text }
        if context.coordinator.lastFocus != focusRequest {
            context.coordinator.lastFocus = focusRequest
            DispatchQueue.main.async { [weak field] in
                guard let field, let window = field.window else { return }
                window.makeFirstResponder(field)
                field.selectText(nil)
            }
        }
    }
}
