import AppKit
import GozcuCore
import SwiftUI

struct HeaderView: View {
    @ObservedObject var store: Store
    /// Araç penceresinin içindeyken marka satırı (başlık, sabitle, menü) sayfa başlığıyla yinelenmesin.
    var showsTitleRow = true

    var body: some View {
        VStack(spacing: 11) {
            if showsTitleRow { titleRow }
            statsRow
        }
    }

    private var titleRow: some View {
            HStack(spacing: 8) {
                Image(systemName: "binoculars.fill")
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(.secondary)
                Text("Gözcü")
                    .font(.system(size: 15, weight: .semibold))
                Spacer()
                IconButton(symbol: store.pinned ? "pin.fill" : "pin", active: store.pinned,
                           help: store.pinned ? "Sabitlemeyi kaldır" : "Ekranda sabit tut") {
                    store.togglePin()
                }
                Menu {
                    Toggle("Oturum açılışında başlat", isOn: Binding(
                        get: { store.launchAtLogin }, set: { store.setLaunchAtLogin($0) }))
                    Divider()
                    Button("Etkinlik İzleyici'yi Aç") {
                        NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Applications/Utilities/Activity Monitor.app"))
                    }
                    Button("Giriş Öğeleri ve Uzantılar…") {
                        if let u = URL(string: "x-apple.systempreferences:com.apple.LoginItems-Settings.extension") {
                            NSWorkspace.shared.open(u)
                        }
                    }
                    Divider()
                    Button("Gözcü'den Çık") { NSApp.terminate(nil) }
                } label: {
                    Image(systemName: "ellipsis")
                        .font(.system(size: 12, weight: .semibold))
                        .frame(width: 26, height: 26)
                        .contentShape(Rectangle())
                }
                .menuStyle(.borderlessButton)
                .menuIndicator(.hidden)
                .fixedSize()
                .help("Seçenekler")
                .accessibilityLabel("Seçenekler")
            }
    }

    private var statsRow: some View {
            HStack(spacing: 8) {
                Gauge(title: "BELLEK", value: Format.gigabytes(store.stats.memUsed),
                      unit: "/ \(Int((Double(store.stats.memTotal) / 1_073_741_824).rounded())) GB",
                      fraction: store.stats.memFraction)
                Gauge(title: "İŞLEMCİ", value: Format.percent(store.stats.cpu), unit: "",
                      fraction: store.stats.cpu / 100)
                Gauge(title: "EKRAN KARTI", value: store.stats.gpu.map(Format.percent) ?? "—", unit: "",
                      fraction: (store.stats.gpu ?? 0) / 100)
            }
    }
}

private struct Gauge: View {
    let title: String
    let value: String
    let unit: String
    let fraction: Double

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title)
                .font(.system(size: 9.5, weight: .semibold))
                .kerning(0.5)
                .foregroundStyle(.secondary)
            HStack(alignment: .firstTextBaseline, spacing: 3) {
                Text(value)
                    .font(.system(size: 19, weight: .semibold, design: .rounded))
                    .monospacedDigit()
                    .contentTransition(.numericText())
                if !unit.isEmpty {
                    Text(unit)
                        .font(.system(size: 10.5, weight: .medium))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .fixedSize()
                }
            }
            GeometryReader { geo in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.primary.opacity(0.1))
                    Capsule().fill(Tone.level(fraction))
                        .frame(width: max(4, geo.size.width * min(1, max(0, fraction))))
                }
            }
            .frame(height: 4)
        }
        .padding(.horizontal, 11)
        .padding(.vertical, 9)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Tone.tile, in: RoundedRectangle(cornerRadius: 13, style: .continuous))
        .animation(.easeOut(duration: 0.35), value: fraction)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(title) \(value) \(unit)")
    }
}

private struct IconButton: View {
    let symbol: String
    var active = false
    let help: String
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(active ? Color.accentColor : Color.secondary)
                .frame(width: 26, height: 26)
                .background(hover ? Tone.hover : .clear, in: Circle())
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(help)
        .accessibilityLabel(help)
    }
}
