import Carbon.HIToolbox
import Foundation
import OtoTiklayiciKit

enum RepeaterInputLabel {
    private static let special = [
        kVK_Return: "Return", kVK_ANSI_KeypadEnter: "Numpad Enter",
        kVK_Tab: "Tab", kVK_Space: "Boşluk", kVK_Delete: "Sil",
        kVK_ForwardDelete: "İleri Sil", kVK_Escape: "Esc",
        kVK_UpArrow: "↑", kVK_DownArrow: "↓", kVK_LeftArrow: "←", kVK_RightArrow: "→",
        kVK_Home: "Home", kVK_End: "End", kVK_PageUp: "Page Up", kVK_PageDown: "Page Down",
        kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5",
        kVK_F6: "F6", kVK_F7: "F7", kVK_F8: "F8", kVK_F9: "F9", kVK_F10: "F10",
        kVK_F11: "F11", kVK_F12: "F12", kVK_F13: "F13", kVK_F14: "F14", kVK_F15: "F15",
        kVK_F16: "F16", kVK_F17: "F17", kVK_F18: "F18", kVK_F19: "F19", kVK_F20: "F20"
    ]

    static func display(_ input: RepeaterInput) -> String {
        switch input {
        case .mouse(0): return "Sol tık"
        case .mouse(1): return "Sağ tık"
        case .mouse(2): return "Orta tık"
        case .mouse(3): return "Geri yan tuşu"
        case .mouse(4): return "İleri yan tuşu"
        case .mouse(let button): return "Fare tuşu \(button + 1)"
        case .key(let code): return special[Int(code)] ?? keyboardLabel(code)
        }
    }

    private static func keyboardLabel(_ code: UInt16) -> String {
        let fallback = "Klavye tuşu \(code)"
        guard let source = TISCopyCurrentKeyboardLayoutInputSource()?.takeRetainedValue(),
              let layoutData = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData)
        else { return fallback }

        let data = Unmanaged<CFData>.fromOpaque(layoutData).takeUnretainedValue() as Data
        var deadKeyState: UInt32 = 0
        var chars = [UniChar](repeating: 0, count: 4)
        var length = 0
        let status = data.withUnsafeBytes { bytes -> OSStatus in
            guard let layout = bytes.bindMemory(to: UCKeyboardLayout.self).baseAddress else { return OSStatus(paramErr) }
            return UCKeyTranslate(layout, code, UInt16(kUCKeyActionDisplay), 0,
                                  UInt32(LMGetKbdType()), UInt32(kUCKeyTranslateNoDeadKeysBit),
                                  &deadKeyState, chars.count, &length, &chars)
        }
        guard status == noErr, length > 0 else { return fallback }
        return String(utf16CodeUnits: chars, count: length).uppercased()
    }
}
