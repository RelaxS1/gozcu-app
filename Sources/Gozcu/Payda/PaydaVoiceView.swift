import AppKit
import AVFoundation
import GozcuCore
import SwiftUI
import UniformTypeIdentifiers

/// Metni açık hesabın sesiyle seslendirir (Payda `sesUret` → ElevenLabs) ve dosyayı verir:
/// panoya kopyalanır (sohbette ⌘V), sürüklenebilir, Finder'da gösterilir.
@MainActor
struct PaydaVoiceView: View {
    @ObservedObject var bridge: PaydaBridge
    let close: () -> Void
    var initialText = ""
    /// Kartın içinde, aşağı doğru açılan dar görünüm (ayrı pencere değil).
    var embedded = false
    /// Önizleme: duygu etiketleri açık çizilsin.
    var startWithTags = false

    @State private var text = ""
    @State private var alias = ""
    @State private var result: URL?
    @State private var tagsOpen = false
    @State private var tagSearch = ""
    @StateObject private var player = VoicePreviewPlayer()
    @FocusState private var focused: Bool

    private var account: String? { bridge.account(for: bridge.currentChat) }
    private static let limit = 2000

    var body: some View {
        VStack(alignment: .leading, spacing: embedded ? 8 : 12) {
            if !embedded {
                HStack(spacing: 10) {
                    ToolIcon(symbol: "waveform.circle.fill", tint: .purple, size: 30)
                    VStack(alignment: .leading, spacing: 1) {
                        Text("Sesli mesaj üret").font(.title3.weight(.semibold))
                        Text("Yazdığını hesabın sesiyle söyletir, dosyayı sana verir.").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                }
            }
            HStack(spacing: 8) {
                Label(account.map { embedded ? $0 : "Hesap: \($0)" } ?? "Hesap eşlenmedi", systemImage: embedded ? "waveform" : "person.crop.circle")
                    .font(embedded ? .caption.weight(.semibold) : .callout).lineLimit(1)
                Spacer(minLength: 4)
                if let aliases = bridge.voiceAliases, !aliases.isEmpty {
                    if !embedded { Text("Ses").font(.callout).foregroundStyle(.secondary) }
                    Picker("", selection: $alias) {
                        if alias.isEmpty { Text("Ses seç").tag("") }
                        ForEach(aliases, id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden().frame(width: embedded ? 120 : 160)
                    .controlSize(embedded ? .small : .regular)
                    .onChange(of: alias) { _, picked in remember(picked) }
                } else if bridge.voiceAliases == nil {
                    ProgressView().controlSize(.small)
                }
            }
            TextEditor(text: $text)
                .font(embedded ? .callout : .body)
                .focused($focused)
                .frame(minHeight: embedded ? 70 : 110, maxHeight: embedded ? 130 : 180)
                .scrollContentBackground(.hidden)
                .padding(embedded ? 4 : 6)
                .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
                .overlay(RoundedRectangle(cornerRadius: Theme.smallCorner).strokeBorder(Theme.cardStroke))
            HStack(spacing: 8) {
                Button { tagsOpen.toggle(); tagSearch = "" } label: {
                    Label("Duygu ekle", systemImage: tagsOpen ? "chevron.up" : "theatermasks")
                }
                .buttonStyle(VoiceChipStyle(selected: tagsOpen))
                .help("Payda’daki duygu etiketleri: [heyecanlı], [güler], [fısıldar]… Metnin sonuna eklenir.")
                Spacer()
                Text("\(text.count) / \(Self.limit)").font(.caption.monospacedDigit())
                    .foregroundStyle(text.count > Self.limit ? Color.red : Color.secondary)
            }
            if tagsOpen { tagPicker }
            if !bridge.voiceStatus.isEmpty { Text(bridge.voiceStatus).font(.caption).foregroundStyle(.orange).lineLimit(3) }
            if let result { resultRow(result) }
            HStack {
                if !embedded {
                    Text("Ses, Payda’nın ElevenLabs bağlantısıyla üretilir; aylık karakter kotasından düşer.")
                        .font(.caption2).foregroundStyle(.tertiary)
                }
                Spacer()
                Button("Kapat") { player.stop(); close() }.keyboardShortcut(.cancelAction)
                    .controlSize(embedded ? .small : .regular)
                Button {
                    Task { await generate() }
                } label: {
                    if bridge.busy { ProgressView().controlSize(.small) } else { Label("Sesi üret", systemImage: "waveform") }
                }
                .buttonStyle(VoiceChipStyle(selected: true, prominent: true))
                .keyboardShortcut(.return, modifiers: .command)
                .disabled(bridge.busy || alias.isEmpty || text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || text.count > Self.limit)
            }
        }
        .padding(embedded ? 10 : 20)
        .frame(width: embedded ? nil : 560)
        .background(embedded ? Color.purple.opacity(0.08) : Color.clear, in: RoundedRectangle(cornerRadius: 10))
        .task {
            if bridge.voiceAliases == nil { await bridge.loadVoices() }
            alias = bridge.voiceAlias(for: account) ?? ""
            if text.isEmpty { text = initialText }
            if startWithTags { tagsOpen = true }
            focused = true
        }
    }

    /// Payda'daki "Duygu ekle": aranabilir, gruplu etiketler; dokununca metne Türkçe etiket girer.
    private var tagPicker: some View {
        VStack(alignment: .leading, spacing: 6) {
            TextField("Duygu ara", text: $tagSearch).textFieldStyle(.roundedBorder).controlSize(.small)
            ScrollView {
                VStack(alignment: .leading, spacing: 6) {
                    let groups = PaydaVoiceTags.groups(matching: tagSearch)
                    if groups.isEmpty { Text("Bu adla duygu yok.").font(.caption).foregroundStyle(.secondary) }
                    ForEach(groups, id: \.title) { group in
                        Text(group.title).font(.caption2.weight(.semibold)).foregroundStyle(.secondary)
                        FlowLayout(spacing: 5) {
                            ForEach(group.tags, id: \.self) { tag in
                                Button("[\(tag)]") { text = PaydaVoiceTags.append(tag, to: text); focused = true }
                                    .buttonStyle(VoiceChipStyle(selected: false))
                            }
                        }
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: embedded ? 150 : 200)
            Text("Etiketli metin ElevenLabs’in yeni (v3) sesiyle okunur.").font(.caption2).foregroundStyle(.tertiary)
        }
    }

    private func resultRow(_ url: URL) -> some View {
        HStack(spacing: 10) {
            Button { player.toggle(url) } label: {
                Image(systemName: player.playing ? "stop.circle.fill" : "play.circle.fill").font(.system(size: 26))
            }
            .buttonStyle(.plain).foregroundStyle(.purple).help(player.playing ? "Durdur" : "Dinle")
            VStack(alignment: .leading, spacing: 1) {
                Text(url.lastPathComponent).font(.callout.weight(.medium)).lineLimit(1)
                Text(embedded ? "Panoda — sohbette ⌘V" : "Panoya kopyalandı — sohbette ⌘V ya da dosyayı sürükle").font(.caption).foregroundStyle(.green)
            }
            Spacer()
            Button { copyFile(url) } label: { Image(systemName: "doc.on.doc") }.help("Dosyayı panoya kopyala")
            if !embedded {
                Button { NSWorkspace.shared.activateFileViewerSelecting([url]) } label: { Image(systemName: "folder") }.help("Finder’da göster")
            }
        }
        .padding(embedded ? 6 : 10)
        .background(Color.purple.opacity(0.1), in: RoundedRectangle(cornerRadius: Theme.smallCorner))
        .onDrag { NSItemProvider(contentsOf: url) ?? NSItemProvider() }
    }

    private func generate() async {
        player.stop()
        guard let url = await bridge.generateVoice(text: text.trimmingCharacters(in: .whitespacesAndNewlines), alias: alias, account: account)
        else { return }
        result = url
        copyFile(url)
    }

    private func copyFile(_ url: URL) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.writeObjects([url as NSURL])
    }

    /// Elle seçilen ses bu hesap için hatırlanır (ad eşleşmesi ya da tek ses zaten otomatik).
    private func remember(_ picked: String) {
        guard let account, !picked.isEmpty else { return }
        var overrides = bridge.settings.voiceOverrides ?? [:]
        if VoiceAliasPicker.pick(account: account, aliases: bridge.voiceAliases ?? [], override: nil) == picked { overrides[account] = nil }
        else { overrides[account] = picked }
        bridge.settings.voiceOverrides = overrides.isEmpty ? nil : overrides
    }
}

/// Odaksız kartta da rengini koruyan küçük düğme (etiket, Duygu ekle, Sesi üret).
struct VoiceChipStyle: ButtonStyle {
    var selected: Bool
    var prominent = false
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.caption.weight(prominent ? .semibold : .medium))
            .foregroundStyle(prominent ? Color.white : (selected ? Color.purple : Color.primary))
            .padding(.horizontal, prominent ? 10 : 7).padding(.vertical, prominent ? 4 : 3)
            .background(RoundedRectangle(cornerRadius: 6, style: .continuous)
                .fill(prominent ? Color.purple.opacity(enabled ? (configuration.isPressed ? 0.7 : 1) : 0.4)
                      : Color.purple.opacity(configuration.isPressed ? 0.25 : (selected ? 0.18 : 0.08))))
            .contentShape(Rectangle())
    }
}

/// Satır satır sarılan yerleşim (duygu etiketleri).
struct FlowLayout: SwiftUI.Layout {
    var spacing: CGFloat = 5

    func sizeThatFits(proposal: ProposedViewSize, subviews: LayoutSubviews, cache: inout ()) -> CGSize {
        arrange(width: proposal.width ?? 260, subviews: subviews).size
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: LayoutSubviews, cache: inout ()) {
        let layout = arrange(width: bounds.width, subviews: subviews)
        for (index, point) in layout.points.enumerated() {
            subviews[index].place(at: CGPoint(x: bounds.minX + point.x, y: bounds.minY + point.y), proposal: .unspecified)
        }
    }

    private func arrange(width: CGFloat, subviews: LayoutSubviews) -> (points: [CGPoint], size: CGSize) {
        var points: [CGPoint] = []
        var x: CGFloat = 0, y: CGFloat = 0, rowHeight: CGFloat = 0, maxX: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > 0, x + size.width > width { x = 0; y += rowHeight + spacing; rowHeight = 0 }
            points.append(CGPoint(x: x, y: y))
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
            maxX = max(maxX, x - spacing)
        }
        return (points, CGSize(width: min(maxX, width), height: y + rowHeight))
    }
}

/// Üretilen sesi dinletir.
@MainActor
final class VoicePreviewPlayer: NSObject, ObservableObject, AVAudioPlayerDelegate {
    @Published private(set) var playing = false
    private var player: AVAudioPlayer?

    func toggle(_ url: URL) {
        if playing { stop(); return }
        player = try? AVAudioPlayer(contentsOf: url)
        player?.delegate = self
        playing = player?.play() ?? false
    }

    func stop() {
        player?.stop()
        player = nil
        playing = false
    }

    nonisolated func audioPlayerDidFinishPlaying(_ player: AVAudioPlayer, successfully flag: Bool) {
        Task { @MainActor in self.playing = false }
    }
}
