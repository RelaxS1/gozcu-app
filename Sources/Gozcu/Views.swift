import SwiftUI

struct RootView: View {
    @ObservedObject var store: Store
    var embedded = false

    var body: some View {
        VStack(spacing: 0) {
            HeaderView(store: store, showsTitleRow: !embedded)
                .padding(.horizontal, 14)
                .padding(.top, 13)
            if !embedded {
                HStack(spacing: 10) {
                    Button { store.onProductivity?() } label: { Label("Ara", systemImage: "magnifyingglass") }
                    Button { store.onHub?(.home) } label: { Label("Tüm araçlar", systemImage: "square.grid.2x2") }
                }.buttonStyle(.bordered).padding(.top, 10)
            }
            TabBar(store: store)
                .padding(.horizontal, 14)
                .padding(.top, 12)
            SearchBar(store: store)
                .padding(.horizontal, 14)
                .padding(.top, 9)
            Group {
                switch store.tab {
                case .apps: AppsList(store: store)
                case .background: BackgroundList(store: store)
                case .system: SystemList(store: store)
                }
            }
            .padding(.top, 6)
            .frame(maxHeight: .infinity)
            FooterView(store: store)
        }
        .frame(minWidth: Layout.width, maxWidth: embedded ? .infinity : Layout.width)
        .frame(height: embedded ? nil : Layout.height)
        .overlay {
            if let c = store.confirm { ConfirmCard(confirm: c, store: store) }
        }
        .animation(.easeOut(duration: 0.16), value: store.confirm?.id)
    }
}
