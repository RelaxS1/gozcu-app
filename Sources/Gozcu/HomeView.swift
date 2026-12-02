import OtoTiklayiciKit
import SwiftUI

/// Başlangıç: selamlama ve her aracın canlı durumuyla kart ızgarası.
@MainActor
struct HomeView: View {
    @ObservedObject var hub: ToolHub
    @ObservedObject var repeater: RepeaterController
    @ObservedObject var replies: ReadyReplies
    @ObservedObject var access: AccessController
    @ObservedObject var payda: PaydaBridge
    @ObservedObject var store: Store
    @State private var hovered: HubSection?

    private var greeting: String {
        switch Calendar.current.component(.hour, from: Date()) {
        case 5..<12: return "Günaydın"
        case 12..<18: return "İyi günler"
        case 18..<23: return "İyi akşamlar"
        default: return "İyi geceler"
        }
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                VStack(alignment: .leading, spacing: 6) {
                    Text(greeting).font(.system(size: 30, weight: .bold, design: .rounded))
                    Text("Araçların tek yerde. Bir karta tıkla ya da ⌘ Boşluk ile hızlı aramayı aç.")
                        .font(.callout).foregroundStyle(.secondary)
                }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 250, maximum: 360), spacing: 16)], spacing: 16) {
                    ForEach(HubSection.tools) { card($0) }
                }
                searchBanner
            }
            .padding(Theme.pagePadding + 4)
            .frame(maxWidth: 1180, alignment: .leading)
        }
        .onAppear { access.refresh() }
    }

    private func card(_ section: HubSection) -> some View {
        let status = self.status(for: section)
        return Button { hub.section = section } label: {
            VStack(alignment: .leading, spacing: 14) {
                HStack(alignment: .top) {
                    ToolIcon(symbol: section.symbol, tint: section.tint, size: 44)
                    Spacer()
                    Image(systemName: "arrow.up.right").font(.caption.weight(.bold)).foregroundStyle(.tertiary)
                        .opacity(hovered == section ? 1 : 0)
                }
                VStack(alignment: .leading, spacing: 4) {
                    Text(section.title).font(.headline)
                    Text(section.detail ?? "").font(.caption).foregroundStyle(.secondary).lineLimit(2)
                        .fixedSize(horizontal: false, vertical: true)
                }
                StatusPill(text: status.text, kind: status.kind)
            }
            .padding(18)
            .frame(maxWidth: .infinity, minHeight: 172, alignment: .topLeading)
            .background(Theme.cardFill, in: RoundedRectangle(cornerRadius: Theme.corner, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: Theme.corner, style: .continuous)
                    .strokeBorder(hovered == section ? section.tint.opacity(0.45) : Theme.cardStroke)
            )
            .shadow(color: .black.opacity(hovered == section ? 0.1 : 0.04), radius: hovered == section ? 12 : 6, y: hovered == section ? 5 : 2)
            .scaleEffect(hovered == section ? 1.012 : 1)
            .animation(.easeOut(duration: 0.15), value: hovered)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hovered = $0 ? section : (hovered == section ? nil : hovered) }
    }

    private func status(for section: HubSection) -> (text: String, kind: StatusPill.Kind) {
        switch section {
        case .tasks:
            let apps = store.snapshot.apps.count
            return (apps > 0 ? "\(apps) uygulama açık" : "Açınca taranır", .info)
        case .translation:
            return (hub.permissions.screenRecordingGranted ? "Hazır" : "Ekran kaydı izni gerekli",
                    hub.permissions.screenRecordingGranted ? .ok : .warning)
        case .video:
            return ("Sürükle bırak ile ekle", .info)
        case .replies:
            let count = replies.library.activeReplies.count
            if !replies.library.expansionEnabled { return ("Kapalı", .off) }
            if !hub.permissions.inputConnected { return ("Dinleyici bekleniyor", .warning) }
            return ("\(count) kısayol hazır", count > 0 ? .ok : .off)
        case .repeater:
            if !repeater.enabled { return ("Kapalı", .off) }
            if repeater.isRepeating { return ("Tıklıyor", .info) }
            return ("Hazır · \(Int(repeater.rate))/sn", .ok)
        case .access:
            guard let status = access.status else { return ("Denetleniyor", .off) }
            if access.helperOutdated || access.pendingSetup { return ("Güncelleme bekliyor", .warning) }
            if !status.enabled { return ("Koruma kapalı", .off) }
            let count = access.targets.count
            return ("Koruma açık · \(count) uygulama", .ok)
        case .payda:
            if payda.signedInEmail == nil { return ("Giriş yapılmadı", .off) }
            if payda.config == nil { return ("Proje seçilmedi", .warning) }
            return ((payda.settings.environment == .live ? "Canlı" : "Test") + " · " + (payda.settings.projectName ?? "proje"), .ok)
        case .home, .permissions:
            return ("", .off)
        }
    }

    private var searchBanner: some View {
        Button { hub.productivity.show() } label: {
            HStack(spacing: 14) {
                Image(systemName: "magnifyingglass").font(.title3).foregroundStyle(Color.accentColor)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Hızlı arama").font(.headline)
                    Text("Uygulama ve dosyaları her yerden aç. Dosya için boşlukla başla.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Text("⌘ Boşluk").font(.callout.monospaced().weight(.medium))
                    .padding(.horizontal, 10).padding(.vertical, 5)
                    .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: 7))
            }
            .card()
        }
        .buttonStyle(.plain)
    }
}
