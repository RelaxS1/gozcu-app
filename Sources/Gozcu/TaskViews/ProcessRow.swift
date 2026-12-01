import GozcuCore
import SwiftUI

struct ProcRow: View {
    @ObservedObject var store: Store
    let group: ProcGroup
    @State private var hover = false
    @State private var hoverClose = false

    private var primary: String {
        switch store.sort {
        case .memory: return Format.bytes(group.memBytes)
        case .cpu: return Format.percent(group.cpu)
        case .gpu: return Format.percent(group.gpu)
        }
    }

    private var secondary: String {
        let gpu = group.gpu >= 0.5 ? " · GPU \(Format.percent(group.gpu))" : ""
        switch store.sort {
        case .memory: return "CPU \(Format.percent(group.cpu))" + gpu
        case .cpu: return Format.bytes(group.memBytes) + gpu
        case .gpu: return Format.bytes(group.memBytes) + " · CPU \(Format.percent(group.cpu))"
        }
    }

    var body: some View {
        HStack(spacing: 10) {
            if let icon = group.iconPath {
                Image(nsImage: IconCache.icon(icon))
                    .resizable()
                    .interpolation(.high)
                    .frame(width: 28, height: 28)
            } else {
                SymbolTile(symbol: group.kind == .system ? "gearshape.fill" : "terminal.fill")
            }
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 4) {
                    Text(group.name)
                        .font(.system(size: 13, weight: .medium))
                        .lineLimit(1)
                        .truncationMode(.middle)
                    if group.needsAdmin {
                        Image(systemName: "lock.fill")
                            .font(.system(size: 8))
                            .foregroundStyle(.tertiary)
                            .help("Yönetici (root) olarak çalışıyor")
                    }
                }
                Text(group.detail)
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
            }
            Spacer(minLength: 6)
            VStack(alignment: .trailing, spacing: 1) {
                Text(primary)
                    .font(.system(size: 12.5, weight: .medium))
                    .monospacedDigit()
                Text(secondary)
                    .font(.system(size: 10.5))
                    .monospacedDigit()
                    .foregroundStyle(.secondary)
            }
            .lineLimit(1)
            .fixedSize()
            closeButton
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 6)
        .background(hover ? Tone.hover : .clear, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .contextMenu {
            Button(group.kind == .app ? "Çık" : "Kapat") { store.requestClose(group) }
                .disabled(group.protected)
            Button("Zorla Kapat") { store.requestForceClose(group) }
                .disabled(group.protected)
            Divider()
            Button("Finder'da Göster") { store.reveal(group) }
        }
        .accessibilityElement(children: .combine)
    }

    @ViewBuilder private var closeButton: some View {
        if store.busy.contains(group.id) {
            ProgressView().controlSize(.small).frame(width: 22, height: 22)
        } else if group.protected {
            Image(systemName: "lock.fill")
                .font(.system(size: 9, weight: .semibold))
                .foregroundStyle(.tertiary)
                .frame(width: 22, height: 22)
                .help("macOS'un çekirdek süreci; kapatılması oturumu düşürür")
                .accessibilityLabel("Korumalı süreç")
        } else {
            Button {
                store.requestClose(group)
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 9, weight: .bold))
                    .foregroundStyle(hoverClose ? Color.white : Color.secondary)
                    .frame(width: 22, height: 22)
                    .background(hoverClose ? Color.red : Color.primary.opacity(hover ? 0.12 : 0.07), in: Circle())
                    .contentShape(Circle())
            }
            .buttonStyle(.plain)
            .onHover { hoverClose = $0 }
            .help(group.kind == .app ? "\(group.name) uygulamasından çık" : "\(group.name) sürecini kapat")
            .accessibilityLabel("\(group.name) kapat")
        }
    }
}
