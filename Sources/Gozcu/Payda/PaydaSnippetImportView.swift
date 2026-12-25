import SwiftUI
import GozcuCore

/// Payda'nın ortak hazır metinlerini Gözcü Hazır Yanıtlar'a aktarma. Her aktarılan metne kısayol ZORUNLU;
/// Gözcü önerir ("Ziraat IBAN" → "/ziraat"), kullanıcı değiştirebilir.
@MainActor
struct PaydaSnippetImportView: View {
    @ObservedObject var bridge: PaydaBridge
    @ObservedObject var replies: ReadyReplies
    var compact = false
    /// Önizleme çizimi ScrollView içeriğini göstermediği için kapatılabilir.
    var scrolls = true
    var close: (() -> Void)?

    @State private var selected = Set<String>()
    @State private var shortcuts: [String: String] = [:]
    @State private var issues: [String: String] = [:]
    @State private var result = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if !compact {
                HStack(spacing: 10) {
                    ToolIcon(symbol: "tray.and.arrow.down.fill", tint: .purple, size: 28)
                    VStack(alignment: .leading, spacing: 1) {
                        Text("Payda metinlerini Hazır Yanıtlar’a ekle").font(.headline)
                        Text("Her metne bir kısayol gerekir; yazınca metin yerine konur.").font(.caption).foregroundStyle(.secondary)
                    }
                }
            }
            if !bridge.snippetsAllowed {
                Text("Payda’daki rolün ortak metinleri okumaya izin vermiyor.").font(.callout).foregroundStyle(.secondary)
            } else if bridge.snippets.isEmpty {
                Text("Payda’da henüz ortak hazır metin yok (Payda → Hazır metinler).").font(.callout).foregroundStyle(.secondary)
            } else {
                let rows = VStack(alignment: .leading, spacing: 6) { ForEach(bridge.snippets) { snippet in row(snippet) } }
                if scrolls {
                    ScrollView { rows }.frame(maxHeight: compact ? 320 : 360).scrollIndicators(.never)
                } else { rows }
                HStack {
                    Button("Hepsini seç") { selected = Set(importable.map(\.id)) }.disabled(importable.isEmpty)
                    Spacer()
                    if let close { Button("Kapat", action: close).keyboardShortcut(.cancelAction) }
                    Button("Seçilenleri ekle (\(selected.count))") { runImport() }
                        .buttonStyle(.borderedProminent).tint(.purple)
                        .disabled(selected.isEmpty)
                        .keyboardShortcut(.defaultAction)
                }
            }
            if !result.isEmpty { Text(result).font(.caption).foregroundStyle(.secondary) }
        }
        .onAppear { suggestAll(); bridge.refreshFromPayda() }
        .onChange(of: bridge.snippets) { suggestAll() }
    }

    private var importable: [PaydaSnippet] { bridge.snippets.filter { replies.existing(content: $0.body) == nil } }

    @ViewBuilder private func row(_ snippet: PaydaSnippet) -> some View {
        let already = replies.existing(content: snippet.body)
        HStack(alignment: .top, spacing: 8) {
            Toggle("", isOn: Binding(get: { selected.contains(snippet.id) }, set: { on in
                if on { selected.insert(snippet.id) } else { selected.remove(snippet.id) }
            }))
            .labelsHidden().toggleStyle(.checkbox).disabled(already != nil)
            VStack(alignment: .leading, spacing: 2) {
                Text(snippet.displayTitle).font(.callout.weight(.medium))
                Text("\(snippet.category) · \(snippet.body.replacingOccurrences(of: "\n", with: " "))")
                    .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                if let issue = issues[snippet.id] { Text(issue).font(.caption).foregroundStyle(.red) }
            }
            Spacer(minLength: 8)
            if let already {
                Label("Ekli: \(already.abbreviation)", systemImage: "checkmark.circle.fill")
                    .font(.caption).foregroundStyle(.green)
            } else {
                TextField("/kısayol", text: Binding(get: { shortcuts[snippet.id] ?? "" }, set: { shortcuts[snippet.id] = $0 }))
                    .textFieldStyle(.roundedBorder).frame(width: 120)
                    .help("Zorunlu. Gözcü önerdi; istediğin gibi değiştir.")
            }
        }
        .padding(.vertical, 3)
    }

    private func suggestAll() {
        if selected.isEmpty { selected = Set(importable.map(\.id)) }
        var taken = Set(replies.replies.map(\.abbreviation))
        for snippet in bridge.snippets where shortcuts[snippet.id] == nil && replies.existing(content: snippet.body) == nil {
            let suggestion = ReadyReplyShortcut.suggest(for: snippet.displayTitle, existing: taken)
            shortcuts[snippet.id] = suggestion
            taken.insert(suggestion)
        }
    }

    private func runImport() {
        let chosen = bridge.snippets.filter { selected.contains($0.id) && replies.existing(content: $0.body) == nil }
        let found = replies.importReplies(chosen.map { ($0.displayTitle, shortcuts[$0.id] ?? "", $0.body) })
        issues = [:]
        for (snippet, issue) in zip(chosen, found) { if let issue { issues[snippet.id] = issue.message } }
        if issues.isEmpty {
            result = "\(chosen.count) metin Hazır Yanıtlar’a eklendi."
            selected = []
        } else {
            result = "Hiçbiri eklenmedi: kısayolları düzelt (kırmızı)."
        }
    }
}
