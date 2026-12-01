import GozcuCore
import SwiftUI

@MainActor
struct ReadyRepliesView: View {
    @ObservedObject var replies: ReadyReplies
    @ObservedObject var permissions: GozcuPermissions
    let openPermissions: () -> Void
    @Binding var selection: ReadyReply.ID?
    @State private var query = ""
    @State private var confirmDelete = false
    @FocusState private var searchFocused: Bool

    private var filtered: [ReadyReply] {
        let needle = query.trimmingCharacters(in: .whitespaces).lowercased()
        guard !needle.isEmpty else { return replies.replies }
        return replies.replies.filter {
            $0.displayTitle.lowercased().contains(needle) || $0.abbreviation.lowercased().contains(needle)
                || $0.content.lowercased().contains(needle)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            PageHeader(section: .replies) {
                HStack(spacing: 10) {
                    statusPill
                    Toggle("Kısayollar", isOn: Binding(get: { replies.library.expansionEnabled },
                                                       set: { replies.setExpansionEnabled($0) }))
                        .toggleStyle(.switch)
                        .help("Kapalıyken yazdığın kısayollar genişletilmez")
                }
            }
            if let error = replies.loadError {
                Label(error, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).font(.callout)
            }
            HStack(alignment: .top, spacing: 16) {
                list.frame(width: 300)
                VStack(spacing: 16) {
                    if let reply = replies.reply(selection) {
                        ReplyEditor(reply: reply, replies: replies, confirmDelete: $confirmDelete)
                            .id(reply.id)
                    } else {
                        emptyEditor
                    }
                    TryOutCard(replies: replies)
                }
            }
            .frame(maxHeight: .infinity, alignment: .top)
        }
        .padding(Theme.pagePadding)
        .onAppear {
            if selection == nil { selection = replies.replies.first?.id }
            permissions.refresh()
        }
        .confirmationDialog("Bu yanıt silinsin mi?", isPresented: $confirmDelete) {
            Button("Sil", role: .destructive) {
                guard let id = selection else { return }
                let index = replies.replies.firstIndex { $0.id == id }
                replies.delete(id)
                if let index, !replies.replies.isEmpty {
                    selection = replies.replies[min(index, replies.replies.count - 1)].id
                } else { selection = nil }
            }
            Button("Vazgeç", role: .cancel) {}
        } message: { Text("Kısayol ve metin kalıcı olarak kaldırılır.") }
    }

    @ViewBuilder private var statusPill: some View {
        if !permissions.accessibilityGranted {
            Button(action: openPermissions) { StatusPill(text: "Erişilebilirlik izni gerekli", kind: .warning) }
                .buttonStyle(.plain)
        } else if !permissions.inputConnected {
            StatusPill(text: "Klavye dinleyicisi bağlanıyor", kind: .warning)
        } else if !replies.library.expansionEnabled {
            StatusPill(text: "Kapalı", kind: .off)
        } else {
            StatusPill(text: "Hazır · \(replies.library.activeReplies.count) kısayol", kind: .ok)
        }
    }

    private var list: some View {
        VStack(spacing: 10) {
            HStack(spacing: 8) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Ara", text: $query).textFieldStyle(.plain).focused($searchFocused)
                }
                .padding(.horizontal, 10).padding(.vertical, 7)
                .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
                Button { selection = replies.add(); query = "" } label: {
                    Image(systemName: "plus").font(.body.weight(.semibold)).frame(width: 30, height: 30)
                }
                .buttonStyle(.plain)
                .background(HubSection.replies.tint.opacity(0.15), in: RoundedRectangle(cornerRadius: Theme.smallCorner))
                .foregroundStyle(HubSection.replies.tint)
                .help("Yeni yanıt (⌘N)")
                .accessibilityLabel("Yeni yanıt")
            }
            ScrollView {
                LazyVStack(spacing: 4) {
                    ForEach(filtered) { reply in row(reply) }
                }
            }
            .overlay {
                if filtered.isEmpty {
                    VStack(spacing: 6) {
                        Image(systemName: "text.bubble").font(.title2).foregroundStyle(.tertiary)
                        Text(query.isEmpty ? "Henüz yanıt yok" : "Eşleşen yanıt yok").foregroundStyle(.secondary)
                    }
                }
            }
        }
        .card(padding: 12)
        .frame(maxHeight: .infinity)
    }

    private func row(_ reply: ReadyReply) -> some View {
        let selected = selection == reply.id
        let issue = replies.issue(for: reply)
        return Button { selection = reply.id } label: {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 3) {
                    Text(reply.displayTitle).font(.callout.weight(.semibold)).lineLimit(1)
                    Text(reply.content.isEmpty ? "Metin yok" : reply.content)
                        .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
                Spacer(minLength: 4)
                if issue != nil {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange).font(.caption)
                        .help(issue?.message ?? "")
                }
                Text(reply.abbreviation)
                    .font(.system(.caption, design: .monospaced).weight(.medium))
                    .padding(.horizontal, 6).padding(.vertical, 2)
                    .background(HubSection.replies.tint.opacity(selected ? 0.25 : 0.12), in: Capsule())
            }
            .padding(.horizontal, 10).padding(.vertical, 8)
            .background(selected ? HubSection.replies.tint.opacity(0.14) : .clear,
                        in: RoundedRectangle(cornerRadius: Theme.smallCorner))
            .opacity(reply.enabled ? 1 : 0.5)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private var emptyEditor: some View {
        VStack(spacing: 10) {
            ToolIcon(symbol: "text.bubble.fill", tint: HubSection.replies.tint, size: 48)
            Text("Bir yanıt seç ya da yenisini ekle").font(.headline)
            Text("Kısayolu herhangi bir uygulamada yazdığında, örneğin /merhaba, yerine yanıt metni gelir.")
                .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            Button("Yeni yanıt") { selection = replies.add() }.buttonStyle(.borderedProminent).tint(HubSection.replies.tint)
        }
        .frame(maxWidth: .infinity, minHeight: 260)
        .card()
    }
}

/// Seçili yanıtın düzenleyicisi. Her değişiklik anında kaydedilir.
@MainActor
private struct ReplyEditor: View {
    @State private var draft: ReadyReply
    let replies: ReadyReplies
    @Binding var confirmDelete: Bool

    init(reply: ReadyReply, replies: ReadyReplies, confirmDelete: Binding<Bool>) {
        _draft = State(initialValue: reply)
        self.replies = replies
        _confirmDelete = confirmDelete
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 14) {
                field("Başlık") {
                    TextField("Örn. Karşılama", text: $draft.label).textFieldStyle(.roundedBorder)
                }
                field("Kısayol") {
                    TextField("/merhaba", text: $draft.abbreviation)
                        .textFieldStyle(.roundedBorder)
                        .font(.system(.body, design: .monospaced))
                        .frame(width: 190)
                }
            }
            if let issue = replies.issue(for: draft) {
                Label(issue.message, systemImage: "exclamationmark.triangle.fill").font(.caption).foregroundStyle(.orange)
            }
            field("Yanıt metni") {
                TextEditor(text: $draft.content)
                    .font(.body)
                    .scrollContentBackground(.hidden)
                    .padding(8)
                    .frame(minHeight: 150, maxHeight: 260)
                    .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
            }
            HStack {
                Toggle("Etkin", isOn: $draft.enabled).toggleStyle(.switch)
                Text(draft.useCount == 0 ? "Henüz kullanılmadı" : "\(draft.useCount) kez kullanıldı")
                    .font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button(role: .destructive) { confirmDelete = true } label: { Label("Sil", systemImage: "trash") }
            }
        }
        .card()
        .onChange(of: draft) { _, value in replies.update(value) }
    }

    private func field<Content: View>(_ title: String, @ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            content()
        }
    }
}

/// Kısayolu güvenle denemek için: yazılanın genişletmeden sonra nasıl görüneceğini gösterir.
@MainActor
private struct TryOutCard: View {
    @ObservedObject var replies: ReadyReplies
    @State private var text = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label("Dene", systemImage: "wand.and.stars").font(.headline)
            TextField("Kısayolu buraya yaz, örneğin “/merhaba”", text: $text).textFieldStyle(.roundedBorder)
            let result = replies.preview(text)
            Text(text.isEmpty ? "Sonuç burada görünür." : result)
                .font(.callout)
                .foregroundStyle(text.isEmpty || result == text ? .secondary : .primary)
                .textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(10)
                .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
            if let last = replies.lastExpansion {
                Text("Son kullanım: “\(last.title)” → \(last.app), \(last.date.formatted(date: .omitted, time: .shortened))")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Text("Kısayol önünde harf yokken çalışır. Yanıt yapıştırılarak eklenir (otomatik düzeltmeye takılmaz); panon hemen geri gelir.")
                .font(.caption).foregroundStyle(.tertiary)
        }
        .card()
    }
}
