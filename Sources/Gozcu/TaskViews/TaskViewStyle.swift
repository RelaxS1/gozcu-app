import SwiftUI

enum Layout {
    static let width: CGFloat = 400
    static let height: CGFloat = 640
    static let corner: CGFloat = 22
}

enum Tone {
    static let tile = Color.primary.opacity(0.06)
    static let hover = Color.primary.opacity(0.08)

    /// Renk yalnız anlam taşıdığında: normalde nötr, yük artınca turuncu/kırmızı.
    static func level(_ fraction: Double) -> Color {
        if fraction >= 0.88 { return .red }
        if fraction >= 0.7 { return .orange }
        return Color.primary.opacity(0.5)
    }
}
