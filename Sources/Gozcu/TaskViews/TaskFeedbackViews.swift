import SwiftUI

struct FooterView: View {
    @ObservedObject var store: Store

    var body: some View {
        VStack(spacing: 0) {
            Rectangle().fill(Color.primary.opacity(0.08)).frame(height: 1)
            HStack(spacing: 7) {
                if let t = store.toast {
                    Image(systemName: t.kind == .ok ? "checkmark.circle.fill"
                          : t.kind == .warn ? "exclamationmark.triangle.fill" : "xmark.octagon.fill")
                        .font(.system(size: 12))
                        .foregroundStyle(t.kind == .ok ? Color.green : t.kind == .warn ? Color.orange : Color.red)
                    Text(t.text)
                        .font(.system(size: 11.5))
                        .lineLimit(3)
                        .fixedSize(horizontal: false, vertical: true)
                } else {
                    Text("\(store.snapshot.total) süreç izleniyor")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                    if store.newCount > 0 {
                        Text("· \(store.newCount) yeni sistem öğesi")
                            .font(.system(size: 11, weight: .medium))
                            .foregroundStyle(.blue)
                    }
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 9)
            .frame(minHeight: 36)
        }
        .animation(.easeOut(duration: 0.15), value: store.toast)
    }
}

struct ConfirmCard: View {
    let confirm: Confirm
    @ObservedObject var store: Store

    var body: some View {
        ZStack {
            Color.black.opacity(0.28)
                .clipShape(RoundedRectangle(cornerRadius: Layout.corner, style: .continuous))
                .onTapGesture { store.confirm = nil }
            VStack(alignment: .leading, spacing: 8) {
                Text(confirm.title)
                    .font(.system(size: 14, weight: .semibold))
                    .fixedSize(horizontal: false, vertical: true)
                Text(confirm.message)
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
                HStack(spacing: 8) {
                    Spacer()
                    SolidButton(title: "Vazgeç", fill: Color.primary.opacity(0.1), text: .primary) {
                        store.confirm = nil
                    }
                    .keyboardShortcut(.cancelAction)
                    SolidButton(title: confirm.action, fill: confirm.destructive ? .red : .blue, text: .white) {
                        let run = confirm.run
                        store.confirm = nil
                        run()
                    }
                }
                .padding(.top, 6)
            }
            .padding(16)
            .frame(width: 312)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 16, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Color.primary.opacity(0.1)))
            .shadow(color: .black.opacity(0.25), radius: 24, y: 8)
            .accessibilityAddTraits(.isModal)
        }
        .transition(.opacity)
    }
}

/// Pencere etkin olmasa da rengini koruyan düz düğme (sistem düğmeleri etkin olmayan panelde grileşir).
private struct SolidButton: View {
    let title: String
    let fill: Color
    let text: Color
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 12.5, weight: .medium))
                .foregroundStyle(text)
                .padding(.horizontal, 14)
                .frame(height: 28)
                .background(fill.opacity(hover ? 0.85 : 1), in: Capsule())
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}
