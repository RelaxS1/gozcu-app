import AppKit

/// Üstten aşağı yerleşen içerik (Ferdium'daki gibi y aşağı doğru artar).
final class SahteKap: NSView {
    override var isFlipped: Bool { true }
}
