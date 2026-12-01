import SwiftUI

struct SectionHeader: View {
    let title: String
    let count: Int
    var expanded: Bool?
    var toggle: (() -> Void)?

    var body: some View {
        let label = HStack(spacing: 6) {
            Text(title.uppercased(with: Locale(identifier: "tr_TR")))
                .font(.system(size: 10, weight: .semibold))
                .kerning(0.5)
            Text("\(count)")
                .font(.system(size: 10, weight: .semibold))
                .monospacedDigit()
                .opacity(0.7)
            Spacer()
            if let expanded {
                Image(systemName: "chevron.right")
                    .font(.system(size: 9, weight: .bold))
                    .rotationEffect(.degrees(expanded ? 90 : 0))
            }
        }
        .foregroundStyle(.secondary)
        .padding(.horizontal, 8)
        .padding(.top, 12)
        .padding(.bottom, 5)
        .contentShape(Rectangle())

        if let toggle {
            Button(action: { withAnimation(.easeOut(duration: 0.15)) { toggle() } }) { label }
                .buttonStyle(.plain)
                .accessibilityLabel("\(title), \(count) öğe, \(expanded == true ? "açık" : "kapalı")")
        } else {
            label
        }
    }
}

struct SymbolTile: View {
    let symbol: String
    var tint: Color = .secondary

    var body: some View {
        RoundedRectangle(cornerRadius: 7, style: .continuous)
            .fill(Color.primary.opacity(0.08))
            .frame(width: 28, height: 28)
            .overlay {
                Image(systemName: symbol)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(tint)
            }
            .accessibilityHidden(true)
    }
}

struct EmptyState: View {
    let symbol: String
    let text: String

    var body: some View {
        VStack(spacing: 8) {
            Image(systemName: symbol)
                .font(.system(size: 24, weight: .light))
                .foregroundStyle(.tertiary)
            Text(text)
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
