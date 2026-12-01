import SwiftUI

struct TabBar: View {
    @ObservedObject var store: Store
    @Namespace private var ns

    private func title(_ t: Store.Tab) -> String {
        switch t {
        case .apps: return "Uygulamalar"
        case .background: return "Arka plan"
        case .system: return "Sistem"
        }
    }

    private func count(_ t: Store.Tab) -> Int {
        switch t {
        case .apps: return store.snapshot.apps.count
        case .background: return store.snapshot.installed.count + store.snapshot.system.count
        case .system: return store.systemItems.count
        }
    }

    var body: some View {
        HStack(spacing: 2) {
            ForEach(Store.Tab.allCases, id: \.self) { t in
                let selected = store.tab == t
                Button {
                    withAnimation(.easeOut(duration: 0.18)) { store.tab = t }
                } label: {
                    HStack(spacing: 5) {
                        Text(title(t))
                            .font(.system(size: 12.5, weight: selected ? .semibold : .medium))
                        Text("\(count(t))")
                            .font(.system(size: 11, weight: .medium))
                            .monospacedDigit()
                            .foregroundStyle(.secondary)
                        if t == .system, store.newCount > 0 {
                            Circle().fill(Color.red).frame(width: 6, height: 6)
                        }
                    }
                    .foregroundStyle(selected ? Color.primary : Color.secondary)
                    .frame(maxWidth: .infinity)
                    .frame(height: 28)
                    .background {
                        if selected {
                            Capsule().fill(Color.primary.opacity(0.12))
                                .matchedGeometryEffect(id: "sekme", in: ns)
                        }
                    }
                    .contentShape(Capsule())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("\(title(t)), \(count(t)) öğe")
                .accessibilityAddTraits(selected ? .isSelected : [])
            }
        }
        .padding(3)
        .background(Tone.tile, in: Capsule())
    }
}

struct SearchBar: View {
    @ObservedObject var store: Store

    var body: some View {
        HStack(spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(.secondary)
                TextField("Ara", text: $store.query)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12.5))
                if !store.query.isEmpty {
                    Button {
                        store.query = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Aramayı temizle")
                }
            }
            .padding(.horizontal, 10)
            .frame(height: 28)
            .background(Tone.tile, in: Capsule())

            if store.tab != .system {
                HStack(spacing: 1) {
                    ForEach(Store.SortKey.allCases, id: \.self) { k in
                        let selected = store.sort == k
                        Button {
                            store.sort = k
                        } label: {
                            Text(k.title)
                                .font(.system(size: 11, weight: selected ? .semibold : .medium))
                                .foregroundStyle(selected ? Color.primary : Color.secondary)
                                .padding(.horizontal, 8)
                                .frame(height: 22)
                                .background(selected ? Color.primary.opacity(0.12) : .clear, in: Capsule())
                                .contentShape(Capsule())
                        }
                        .buttonStyle(.plain)
                        .help("\(k.title) kullanımına göre sırala")
                        .accessibilityLabel("\(k.title) kullanımına göre sırala")
                    }
                }
                .padding(3)
                .background(Tone.tile, in: Capsule())
            }
        }
    }
}
