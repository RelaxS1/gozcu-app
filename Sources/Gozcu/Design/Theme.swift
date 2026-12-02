import SwiftUI

/// Gözcü tasarım dili: sakin yüzeyler, araç başına tek renk, yuvarlak kartlar.
enum Theme {
    static let corner: CGFloat = 14
    static let smallCorner: CGFloat = 9
    static let pagePadding: CGFloat = 28
    static let cardPadding: CGFloat = 18
    static let sidebarWidth: CGFloat = 228

    static let cardFill = Color(nsColor: .controlBackgroundColor).opacity(0.72)
    static let cardStroke = Color.primary.opacity(0.08)
    static let subtleFill = Color.primary.opacity(0.045)
    static let hoverFill = Color.primary.opacity(0.07)

    static func gradient(_ tint: Color) -> LinearGradient {
        LinearGradient(colors: [tint.opacity(0.95), tint.opacity(0.72)], startPoint: .topLeading, endPoint: .bottomTrailing)
    }
}
