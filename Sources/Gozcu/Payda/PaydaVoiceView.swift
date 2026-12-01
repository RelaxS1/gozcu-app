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

    @State private var text = ""
    @State private var alias = ""
    @State private var result: URL?
    @StateObject private var player = VoicePreviewPlayer()
    @FocusState private var focused: Bool

    private var account: String? { bridge.account(for: bridge.currentChat) }
    private static let limit = 2000

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                ToolIcon(symbol: "waveform.circle.fill", tint: .purple, size: 30)
                VStack(alignment: .leading, spacing: 1) {
                    Text("Sesli mesaj üret").font(.title3.weight(.semibold))
                    Text("Yazdığını hesabın sesiyle söyletir, dosyayı sana verir.").font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
            }
            HStack(spacing: 10) {
                Label(account.map { "Hesap: \($0)" } ?? "Hesap eşlenmedi", systemImage: "person.crop.circle")
                    .font(.callout)
                Spacer()
                if let aliases = bridge.voiceAliases, !aliases.isEmpty {
                    Text("Ses").font(.callout).foregroundStyle(.secondary)
                    Picker("", selection: $alias) {
                        if alias.isEmpty { Text("Seç").tag("") }
                        ForEach(aliases, id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden().frame(width: 160)
                    .onChange(of: alias) { _, picked in remember(picked) }
                } else if bridge.voiceAliases == nil {
                    ProgressView().controlSize(.small)
                }
            }
            TextEditor(text: $text)
                .font(.body)
                .focused($focused)
                .frame(minHeight: 110, maxHeight: 180)
                .scrollContentBackground(.hidden)
                .padding(6)
                .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
                .overlay(RoundedRectangle(cornerRadius: Theme.smallCorner).strokeBorder(Theme.cardStroke))
            HStack {
                Text("\(text.count) / \(Self.limit) karakter").font(.caption.monospacedDigit())
                    .foregroundStyle(text.count > Self.limit ? Color.red : Color.secondary)
                Spacer()
                if !bridge.voiceStatus.isEmpty { Text(bridge.voiceStatus).font(.caption).foregroundStyle(.orange).lineLimit(2) }
            }
            if let result { resultRow(result) }
            HStack {
                Text("Ses, Payda’nın ElevenLabs bağlantısıyla üretilir; aylık karakter kotasından düşer.")
                    .font(.caption2).foregroundStyle(.tertiary)
                Spacer()
                Button("Kapat") { player.stop(); close() }.keyboardShortcut(.cancelAction)
                Button {
                    Task { await generate() }
                } label: {
                    if bridge.busy { ProgressView().controlSize(.small) } else { Label("Sesi üret", systemImage: "waveform") }
                }
                .buttonStyle(.borderedProminent).tint(.purple)
                .keyboardShortcut(.return, modifiers: .command)
                .disabled(bridge.busy || alias.isEmpty || text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || text.count > Self.limit)
            }
        }
        .padding(20)
        .frame(width: 560)
        .task {
            if bridge.voiceAliases == nil { await bridge.loadVoices() }
            alias = bridge.voiceAlias(for: account) ?? ""
            if text.isEmpty { text = initialText }
            focused = true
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
                Text("Panoya kopyalandı — sohbette ⌘V ya da dosyayı sürükle").font(.caption).foregroundStyle(.green)
            }
            Spacer()
            Button { copyFile(url) } label: { Image(systemName: "doc.on.doc") }.help("Dosyayı panoya kopyala")
            Button { NSWorkspace.shared.activateFileViewerSelecting([url]) } label: { Image(systemName: "folder") }.help("Finder’da göster")
        }
        .padding(10)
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
