import SwiftUI

struct ProductivityView: View {
    @ObservedObject var model: Productivity
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 12) {
                Image(systemName: "magnifyingglass").font(.system(size: 22)).foregroundStyle(.secondary)
                LauncherSearchField(text: $model.query, focusRequest: model.focusRequest,
                                    onMove: model.moveSelection, onSubmit: { model.openSelected(reveal: $0) },
                                    onCancel: { model.dismiss() }, onNumber: model.openNumber)
                    .frame(height: 36)
                Text("esc").font(.caption).foregroundStyle(.tertiary)
            }
            Text(model.searchHint).font(.caption).foregroundStyle(.secondary)
            Divider()
            ScrollViewReader { reader in
                ScrollView {
                    LazyVStack(spacing: 3) {
                        ForEach(Array(model.results.enumerated()), id: \.element.path) { index, url in
                            Button { model.open(url) } label: {
                                HStack(spacing: 10) {
                                    Image(nsImage: IconCache.icon(url.path)).resizable().frame(width: 30, height: 30)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(LauncherSearchEngine.title(for: url)).font(.system(size: 14, weight: .medium)).lineLimit(1)
                                        Text(url.deletingLastPathComponent().path.replacingOccurrences(of: NSHomeDirectory(), with: "~"))
                                            .font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                                    }
                                    Spacer(minLength: 2)
                                    if index < 9 { Text("⌘\(index + 1)").font(.caption).foregroundStyle(.tertiary) }
                                }.padding(9).frame(maxWidth: .infinity, alignment: .leading)
                                    .background(index == model.selectedIndex ? Color.accentColor.opacity(0.2) : .clear,
                                                in: RoundedRectangle(cornerRadius: 9))
                            }.buttonStyle(.plain).id(url.path)
                                .accessibilityValue(index == model.selectedIndex ? "Seçili" : "")
                        }
                    }
                }.overlay {
                    if model.results.isEmpty {
                        Text(model.query.isEmpty ? "Uygulama adını yaz." : "Sonuç bulunamadı.")
                            .foregroundStyle(.secondary).font(.callout)
                    }
                }.onChange(of: model.selectedIndex) { _, index in
                    if model.results.indices.contains(index) { reader.scrollTo(model.results[index].path, anchor: .center) }
                }
            }.frame(maxHeight: .infinity)
            Divider()
            HStack(spacing: 6) {
                ForEach([HubSection.home] + HubSection.tools) { section in
                    Button { model.showHub(section) } label: {
                        HStack(spacing: 6) {
                            ToolIcon(symbol: section.symbol, tint: section.tint, size: 20)
                            if section == .home { Text("Araçlar").font(.caption.weight(.medium)) }
                        }
                        .padding(.horizontal, 6).padding(.vertical, 4)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help(section.title)
                    .accessibilityLabel(section.title)
                }
                Spacer()
            }
            if !model.message.isEmpty { Text(model.message).font(.caption).foregroundStyle(.secondary).lineLimit(3) }
        }.padding(18).frame(width: Productivity.panelWidth, height: model.windowHeight)
    }
}
