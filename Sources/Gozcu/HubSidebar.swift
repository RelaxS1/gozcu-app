import SwiftUI

@MainActor
struct HubSidebar: View {
    @ObservedObject var hub: ToolHub
    @ObservedObject var permissions: GozcuPermissions
    @State private var hovered: HubSection?

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            brand
                .padding(.top, 44)
                .padding(.bottom, 18)
                .padding(.horizontal, 6)
            UpdateButton().padding(.bottom, 6)
            PermissionPrompts(permissions: permissions).padding(.bottom, 10)
            row(.home)
            Text("ARAÇLAR")
                .font(.caption2.weight(.semibold)).foregroundStyle(.tertiary)
                .padding(.horizontal, 10).padding(.top, 14).padding(.bottom, 4)
            ForEach(HubSection.tools) { row($0) }
            Spacer(minLength: 12)
            row(.permissions)
            searchButton.padding(.top, 8)
            inputStatus.padding(.horizontal, 10).padding(.top, 10)
        }
        .padding(.horizontal, 12)
        .padding(.bottom, 14)
        .frame(maxHeight: .infinity, alignment: .top)
        .background(VisualEffectBackground(material: .sidebar))
    }

    private var brand: some View {
        HStack(spacing: 10) {
            ToolIcon(symbol: "binoculars.fill", tint: .accentColor, size: 34)
            VStack(alignment: .leading, spacing: 0) {
                Text("Gözcü").font(.system(size: 17, weight: .bold, design: .rounded))
                Text("Mac araç kutusu").font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private func row(_ section: HubSection) -> some View {
        let selected = hub.section == section
        return Button { hub.section = section } label: {
            HStack(spacing: 10) {
                ToolIcon(symbol: section.symbol, tint: section.tint, size: 24)
                Text(section.title).font(.callout.weight(selected ? .semibold : .regular))
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8).padding(.vertical, 6)
            .background(
                RoundedRectangle(cornerRadius: Theme.smallCorner, style: .continuous)
                    .fill(selected ? Color.primary.opacity(0.1) : (hovered == section ? Theme.hoverFill : .clear))
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovered = $0 ? section : (hovered == section ? nil : hovered) }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private var searchButton: some View {
        Button { hub.productivity.show() } label: {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                Text("Hızlı ara").foregroundStyle(.secondary)
                Spacer()
                Text("⌘ Boşluk").font(.caption.monospaced()).foregroundStyle(.tertiary)
            }
            .font(.callout)
            .padding(.horizontal, 10).padding(.vertical, 8)
            .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: Theme.smallCorner, style: .continuous).strokeBorder(Theme.cardStroke))
        }
        .buttonStyle(.plain)
    }

    private var inputStatus: some View {
        HStack(spacing: 6) {
            Circle().fill(permissions.inputConnected ? Color.green : Color.orange).frame(width: 7, height: 7)
            Text(permissions.inputConnected ? "Klavye ve fare dinleniyor" : "Dinleyici bağlı değil")
                .font(.caption).foregroundStyle(.secondary)
        }
        .help("Hazır Yanıtlar, OtoTıklayıcı ve ⌃V düzeltme bu dinleyiciyi kullanır")
    }
}
