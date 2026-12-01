import Foundation

/// Gözcü aramasını açan kısayolun karar mantığı (saf; ortak olay musluğu kullanır).
///
/// İki tetik kabul edilir:
/// - ⌘ Boşluk: asıl kısayol.
/// - ⌃ Boşluk: Sami'nin ASUS klavyesinde Control tuşları ⌘'a eşli; Logitech klavyede bu eşleme yok,
///   aynı fiziksel tuş ⌃ üretiyor. Alışkanlık her iki klavyede de çalışsın diye kabul edilir.
///   ⌃ Boşluk'un kendi anlamı olan terminallerde uygulamaya bırakılır.
/// Başka değiştirici (⌥, ⇧ ya da ikili kombinasyon) varsa tetiklenmez: ⌥⌘ Boşluk Finder araması,
/// ⌃⌥⌘ Boşluk Spotlight'tır.
public enum LauncherHotkey {
    public static let spaceKeyCode: Int64 = 49

    public enum Trigger: String, Sendable {
        case command = "⌘ Boşluk"
        case control = "⌃ Boşluk"
    }

    // CGEventFlags ham değerleri (CoreGraphics'e bağımlı olmamak için).
    public static let shiftMask: UInt64 = 0x0002_0000
    public static let controlMask: UInt64 = 0x0004_0000
    public static let optionMask: UInt64 = 0x0008_0000
    public static let commandMask: UInt64 = 0x0010_0000

    /// ⌃ ile başlayan kısayolların kendi anlamı olduğu uygulamalar (kabuk, Vim, Emacs).
    public static let terminalBundleIDs: Set<String> = [
        "com.apple.Terminal", "com.googlecode.iterm2", "dev.warp.Warp-Stable",
        "net.kovidgoyal.kitty", "org.alacritty", "io.alacritty", "com.mitchellh.ghostty",
        "co.zeit.hyper", "com.github.wez.wezterm",
    ]

    public static func trigger(keyCode: Int64, flags: UInt64, frontmostBundleID: String?) -> Trigger? {
        guard keyCode == spaceKeyCode else { return nil }
        let modifiers = flags & (shiftMask | controlMask | optionMask | commandMask)
        switch modifiers {
        case commandMask:
            return .command
        case controlMask:
            return terminalBundleIDs.contains(frontmostBundleID ?? "") ? nil : .control
        default:
            return nil
        }
    }

    /// Günlük için okunur değiştirici adı (ör. "⌃⌘").
    public static func describe(flags: UInt64) -> String {
        var text = ""
        if flags & controlMask != 0 { text += "⌃" }
        if flags & optionMask != 0 { text += "⌥" }
        if flags & shiftMask != 0 { text += "⇧" }
        if flags & commandMask != 0 { text += "⌘" }
        return text.isEmpty ? "yok" : text
    }
}
