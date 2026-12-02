import SwiftUI

/// Kısa durum rozeti: renkli nokta + metin.
struct StatusPill: View {
    enum Kind { case ok, warning, off, info }

    let text: String
    let kind: Kind

    private var color: Color {
        switch kind {
        case .ok: return .green
        case .warning: return .orange
        case .off: return .secondary
        case .info: return .accentColor
        }
    }

    var body: some View {
        HStack(spacing: 6) {
            Circle().fill(color).frame(width: 7, height: 7)
            Text(text).font(.caption.weight(.medium)).lineLimit(1)
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 4)
        .background(color.opacity(kind == .off ? 0.08 : 0.13), in: Capsule())
        .foregroundStyle(kind == .off ? Color.secondary : Color.primary)
    }
}
