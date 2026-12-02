import GozcuCore
import SwiftUI

struct SystemList: View {
    @ObservedObject var store: Store

    private static let sections: [(SystemItem.Section, String)] = [
        (.network, "Ağ ve DNS"), (.startup, "Başlangıç öğeleri"), (.extensions, "Sistem uzantıları"),
    ]

    var body: some View {
        if !store.systemScanned {
            VStack(spacing: 10) {
                ProgressView().controlSize(.small)
                Text("Sistem taranıyor…").font(.system(size: 12)).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            ScrollView {
                LazyVStack(spacing: 1) {
                    ForEach(Self.sections, id: \.0.rawValue) { section, title in
                        let items = store.items(in: section)
                        if !items.isEmpty {
                            SectionHeader(title: title, count: items.count)
                            ForEach(items) { SystemRow(store: store, item: $0) }
                        }
                    }
                    if store.systemItems.isEmpty {
                        EmptyState(symbol: "checkmark.shield", text: "Sisteme etki eden bir öğe bulunamadı")
                    }
                    if !store.removed.isEmpty {
                        SectionHeader(title: "Kaldırılanlar", count: store.removed.count)
                        ForEach(store.removed) { RemovedRow(store: store, record: $0) }
                    }
                }
                .padding(.horizontal, 8)
                .padding(.bottom, 8)
            }
            .scrollIndicators(.never)
        }
    }
}

private struct SystemRow: View {
    @ObservedObject var store: Store
    let item: SystemItem
    @State private var hover = false

    private var stateView: (Color, String) {
        switch item.state {
        case .active(let s): return (.green, s)
        case .idle(let s): return (Color.primary.opacity(0.3), s)
        case .blocked: return (.orange, "Engelli")
        case .info(let s): return (.blue, s)
        }
    }

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            SymbolTile(symbol: item.symbol, tint: item.isNew ? .blue : .secondary)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(item.title)
                        .font(.system(size: 13, weight: .medium))
                        .lineLimit(1)
                        .truncationMode(.middle)
                    if item.isNew {
                        Text("YENİ")
                            .font(.system(size: 8.5, weight: .bold))
                            .kerning(0.3)
                            .foregroundStyle(.white)
                            .padding(.horizontal, 5)
                            .padding(.vertical, 1.5)
                            .background(Color.blue, in: Capsule())
                            .fixedSize()
                    }
                    Spacer(minLength: 4)
                    let (color, text) = stateView
                    HStack(spacing: 4) {
                        Circle().fill(color).frame(width: 6, height: 6)
                        Text(text)
                            .font(.system(size: 10.5, weight: .medium))
                            .foregroundStyle(.secondary)
                    }
                    .fixedSize()
                }
                HStack(spacing: 5) {
                    Text(item.detail)
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                        .help(item.detail)
                    Spacer(minLength: 2)
                    if store.busy.contains(item.id) {
                        ProgressView().controlSize(.small).frame(height: 22)
                    } else {
                        ForEach(store.actions(for: item), id: \.self) { a in
                            PillButton(title: a.title, help: a.help, destructive: a.destructive,
                                       prominent: a == .acknowledge) {
                                store.perform(a, on: item)
                            }
                        }
                        let extra = store.menuActions(for: item)
                        if !extra.isEmpty {
                            Menu {
                                ForEach(extra, id: \.self) { a in
                                    Button(a.title) { store.perform(a, on: item) }
                                }
                            } label: {
                                Image(systemName: "ellipsis")
                                    .font(.system(size: 11, weight: .semibold))
                                    .frame(width: 20, height: 22)
                                    .contentShape(Rectangle())
                            }
                            .menuStyle(.borderlessButton)
                            .menuIndicator(.hidden)
                            .fixedSize()
                            .accessibilityLabel("Diğer eylemler")
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 7)
        .background(hover ? Tone.hover : .clear, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .contentShape(Rectangle())
        .onHover { hover = $0 }
    }
}

private struct RemovedRow: View {
    @ObservedObject var store: Store
    let record: RemovedRecord

    private static let dateFormat: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "tr_TR")
        f.dateFormat = "d MMM HH:mm"
        return f
    }()

    var body: some View {
        HStack(spacing: 10) {
            SymbolTile(symbol: "archivebox")
            VStack(alignment: .leading, spacing: 1) {
                Text(record.title)
                    .font(.system(size: 13, weight: .medium))
                    .lineLimit(1)
                    .truncationMode(.middle)
                Text((record.kind == .dns
                      ? "Eski DNS: " + (record.servers ?? []).joined(separator: ", ")
                      : "Başlangıç kaydı") + " · " + Self.dateFormat.string(from: record.date))
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 6)
            if store.busy.contains("geri:" + record.id) {
                ProgressView().controlSize(.small)
            } else {
                PillButton(title: "Geri al", help: "Kaldırılan öğeyi eski yerine koy", destructive: false) {
                    store.restore(record)
                }
            }
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 7)
    }
}

private struct PillButton: View {
    let title: String
    let help: String
    let destructive: Bool
    var prominent = false
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            Text(title)
                .font(.system(size: 11.5, weight: .medium))
                .foregroundStyle(prominent ? Color.white : destructive ? Color.red : Color.primary)
                .padding(.horizontal, 9)
                .frame(height: 22)
                .background(background, in: Capsule())
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(help)
    }

    private var background: Color {
        if prominent { return Color.blue.opacity(hover ? 1 : 0.85) }
        if destructive { return Color.red.opacity(hover ? 0.22 : 0.1) }
        return Color.primary.opacity(hover ? 0.16 : 0.08)
    }
}
