import SwiftUI

struct AppsList: View {
    @ObservedObject var store: Store

    var body: some View {
        let apps = store.arranged(store.snapshot.apps)
        if apps.isEmpty {
            EmptyState(symbol: "macwindow", text: store.query.isEmpty
                       ? "Açık uygulama yok" : "“\(store.query)” ile eşleşen uygulama yok")
        } else {
            ScrollView {
                LazyVStack(spacing: 1) {
                    ForEach(apps) { ProcRow(store: store, group: $0) }
                }
                .padding(.horizontal, 8)
                .padding(.bottom, 8)
            }
            .scrollIndicators(.never)
        }
    }
}

struct BackgroundList: View {
    @ObservedObject var store: Store

    var body: some View {
        let installed = store.arranged(store.snapshot.installed)
        let system = store.arranged(store.snapshot.system)
        let expanded = store.showSystemProcs || !store.query.isEmpty
        if installed.isEmpty, system.isEmpty {
            EmptyState(symbol: "gearshape.2", text: store.query.isEmpty
                       ? "Süreçler okunuyor…" : "“\(store.query)” ile eşleşen süreç yok")
        } else {
            ScrollView {
                LazyVStack(spacing: 1) {
                    SectionHeader(title: "Yüklü yazılımlar ve betikler", count: installed.count)
                    ForEach(installed) { ProcRow(store: store, group: $0) }
                    SectionHeader(title: "macOS sistem süreçleri", count: system.count,
                                  expanded: expanded) {
                        store.showSystemProcs.toggle()
                    }
                    if expanded {
                        ForEach(system) { ProcRow(store: store, group: $0) }
                    }
                }
                .padding(.horizontal, 8)
                .padding(.bottom, 8)
            }
            .scrollIndicators(.never)
        }
    }
}
