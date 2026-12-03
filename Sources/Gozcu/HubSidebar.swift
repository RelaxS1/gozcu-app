import SwiftUI

@MainActor
struct HubSidebar: View {
    @ObservedObject var hub: ToolHub
    @ObservedObject var permissions: GozcuPermissions
    var body: some View {
        ToolboxSidebar(selected: hub.section, open: { hub.section = $0 }, version: Updater.currentVersion) {
            UpdateButton()
            PermissionPrompts(permissions: permissions)
        }
    }
}

struct ToolboxSidebar<Status: View>: View {
    let selected: HubSection
    let open: (HubSection) -> Void
    let version: String
    @ViewBuilder var status: () -> Status
    @State private var hovered: HubSection?

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 10) {
                ToolboxIcon(section: .home, size: 34)
                VStack(alignment: .leading, spacing: 0) {
                    Text("Gözcü").font(.system(size: 17, weight: .bold)).foregroundStyle(ToolboxStyle.text)
                    Text(ToolboxStyle.layout.subheading).font(.system(size: 11)).foregroundStyle(ToolboxStyle.secondary)
                }
            }
            .padding(.top, 36).padding(.bottom, 18).padding(.horizontal, 6)
            status()
            Text("ARAÇLAR").font(.system(size: 10.5, weight: .semibold))
                .foregroundStyle(ToolboxStyle.secondary)
                .padding(.horizontal, 10).padding(.bottom, 4)
            ScrollView {
                VStack(spacing: 2) {
                    ForEach(HubSection.navigation) { row($0) }
                }
            }
            Text("Sürüm \(version)").font(.system(size: 11))
                .foregroundStyle(ToolboxStyle.secondary).padding(.horizontal, 10).padding(.top, 8)
        }
        .padding(.horizontal, 12)
        .padding(.bottom, 14)
        .frame(maxHeight: .infinity, alignment: .top)
        .background(ToolboxStyle.sidebar)
    }

    private func row(_ section: HubSection) -> some View {
        let selected = self.selected == section
        return Button { open(section) } label: {
            HStack(spacing: 10) {
                ToolboxIcon(section: section, size: 24)
                Text(section.title).font(.system(size: 13)).foregroundStyle(ToolboxStyle.text)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8).padding(.vertical, 6)
            .background(selected || hovered == section ? ToolboxStyle.selection : .clear,
                        in: RoundedRectangle(cornerRadius: 9))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovered = $0 ? section : (hovered == section ? nil : hovered) }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}
