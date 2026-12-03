import SwiftUI

/// Başlangıç ekranı yalnızca araç kataloğunu okur. Arka plan işlerini veya canlı taramaları gözlemlemez.
@MainActor
struct HomeView: View {
    let open: (HubSection) -> Void
    @State private var hovered: HubSection?
    private let layout = ToolboxStyle.layout

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Gözcü").font(.system(size: 30, weight: .bold)).foregroundStyle(ToolboxStyle.text)
                    Text(layout.subtitle).font(.system(size: 13)).foregroundStyle(ToolboxStyle.secondary)
                }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: CGFloat(layout.cardWidth)), spacing: CGFloat(layout.gap))],
                          alignment: .leading, spacing: CGFloat(layout.gap)) {
                    ForEach(HubSection.tools) { card($0) }
                }
            }
            .padding(CGFloat(layout.pagePadding))
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func card(_ section: HubSection) -> some View {
        Button { open(section) } label: {
            VStack(alignment: .leading, spacing: 10) {
                ToolboxIcon(section: section, size: 44)
                VStack(alignment: .leading, spacing: 3) {
                    Text(section.title).font(.system(size: 15, weight: .semibold)).foregroundStyle(ToolboxStyle.text)
                    if let detail = section.detail {
                        Text(detail).font(.system(size: 12)).foregroundStyle(ToolboxStyle.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
            .padding(16)
            .frame(maxWidth: .infinity, minHeight: CGFloat(layout.cardSize), alignment: .topLeading)
            .background(ToolboxStyle.card, in: RoundedRectangle(cornerRadius: CGFloat(layout.radius)))
            .overlay(RoundedRectangle(cornerRadius: CGFloat(layout.radius))
                .strokeBorder(hovered == section ? ToolboxStyle.color(section.tool.tint) : ToolboxStyle.border))
            .contentShape(RoundedRectangle(cornerRadius: CGFloat(layout.radius)))
        }
        .buttonStyle(.plain)
        .onHover { hovered = $0 ? section : (hovered == section ? nil : hovered) }
    }
}
