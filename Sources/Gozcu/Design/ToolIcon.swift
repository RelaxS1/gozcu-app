import SwiftUI

/// Sistem Ayarları tarzı renkli simge kutusu.
struct ToolIcon: View {
    let symbol: String
    let tint: Color
    var size: CGFloat = 28

    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.27, style: .continuous)
            .fill(Theme.gradient(tint))
            .overlay(
                RoundedRectangle(cornerRadius: size * 0.27, style: .continuous)
                    .strokeBorder(.white.opacity(0.18), lineWidth: 0.5)
            )
            .overlay(
                Image(systemName: symbol)
                    .font(.system(size: size * 0.5, weight: .semibold))
                    .foregroundStyle(.white)
                    .symbolRenderingMode(.hierarchical)
            )
            .frame(width: size, height: size)
            .shadow(color: tint.opacity(0.28), radius: size * 0.12, y: size * 0.05)
            .accessibilityHidden(true)
    }
}
