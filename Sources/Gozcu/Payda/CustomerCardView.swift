import GozcuCore
import SwiftUI

/// Sohbetin yanında duran küçük müşteri kartı.
@MainActor
struct CustomerCardView: View {
    @ObservedObject var bridge: PaydaBridge
    let openForm: (PaydaFormMode) -> Void
    var openVoice: () -> Void = {}
    var openReminder: () -> Void = {}
    var openImport: () -> Void = {}
    var openBlock: (PaydaBlockMode) -> Void = { _ in }
    var onResize: (CGSize) -> Void = { _ in }

    @State private var copiedID: String?
    /// Dolandırıcı kartı açılınca birkaç kez kırmızı yanıp söner, sonra parlak kırmızı kalır.
    @State private var glow = false

    private var isFraud: Bool {
        if case .found(let card) = bridge.customer, bridge.currentChat?.phone != nil { return card.fraud }
        return false
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            header
            content
            reminders
            suggestions
            actions
            dangerActions
        }
        .padding(14)
        .frame(width: 290, alignment: .leading)
        .background(isFraud ? Color.red.opacity(glow ? 0.42 : 0.24) : Color.clear)
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous)
            .strokeBorder(Color.red.opacity(isFraud ? (glow ? 1 : 0.75) : 0), lineWidth: 3))
        .task(id: isFraud ? bridge.currentChat?.phone : nil) {
            guard isFraud else { glow = false; return }
            for _ in 0..<4 {
                withAnimation(.easeInOut(duration: 0.45)) { glow = true }
                try? await Task.sleep(for: .milliseconds(450))
                withAnimation(.easeInOut(duration: 0.45)) { glow = false }
                try? await Task.sleep(for: .milliseconds(450))
            }
            withAnimation(.easeInOut(duration: 0.45)) { glow = true }
        }
        .fixedSize(horizontal: false, vertical: true)
        .background(GeometryReader { proxy in Color.clear.preference(key: CardSizeKey.self, value: proxy.size) })
        .onPreferenceChange(CardSizeKey.self) { size in MainActor.assumeIsolated { onResize(size) } }
    }

    private var header: some View {
        HStack(spacing: 8) {
            ToolIcon(symbol: "person.crop.rectangle.stack.fill", tint: .purple, size: 22)
            VStack(alignment: .leading, spacing: 1) {
                Text(bridge.currentChat?.phone ?? bridge.currentChat?.chatName ?? "Numara okunamadı").font(.callout.weight(.semibold).monospacedDigit())
                    .foregroundStyle(isFraud ? Color.red : Color.primary)
                Text([bridge.currentChat?.appName, bridge.account(for: bridge.currentChat).map { "Hesap: \($0)" } ?? "Hesap eşlenmedi"]
                        .compactMap { $0 }.joined(separator: " · "))
                    .font(.caption2).foregroundStyle(.secondary)
            }
            Spacer(minLength: 4)
            if !bridge.unfilledPhones.isEmpty {
                Label("\(bridge.unfilledPhones.count)", systemImage: "pencil.line")
                    .font(.caption2.weight(.semibold).monospacedDigit())
                    .padding(.horizontal, 6).padding(.vertical, 2)
                    .background(Color.purple.opacity(0.18), in: Capsule())
                    .foregroundStyle(.purple)
                    .help("Bugün yazıştığın ama Payda’ya girilmemiş sohbet sayısı. Gün sonunda bir kez hatırlatılır.")
            }
        }
    }

    @ViewBuilder private var content: some View {
        if bridge.currentChat?.phone == nil {
            Text(bridge.currentChat?.chatName != nil
                 ? "Rehberde kayıtlı kişi; WhatsApp numarasını göstermiyor. Formda numarayı bir kez yaz, Gözcü bu kişiyle hatırlar."
                 : "Bu sohbette numara okunamadı. Formda numarayı elle yazabilirsin.")
                .font(.caption).foregroundStyle(.secondary)
        } else {
            switch bridge.customer {
            case .idle, .loading:
                ProgressView().controlSize(.small)
            case .notFound:
                StatusPill(text: "Yeni müşteri — Payda’da kart yok", kind: .info)
            case .failed(let error):
                Text(error).font(.caption).foregroundStyle(.orange)
            case .found(let card):
                found(card)
            }
        }
    }

    private func found(_ card: PaydaCustomer) -> some View {
        let risk = card.noPurchaseRisk(threshold: bridge.riskThreshold)
        return VStack(alignment: .leading, spacing: 6) {
            if card.fraud {
                VStack(alignment: .leading, spacing: 3) {
                    Label("DOLANDIRICI", systemImage: "exclamationmark.shield.fill")
                        .font(.title2.weight(.heavy)).foregroundStyle(.white)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 5)
                        .background(Color.red, in: RoundedRectangle(cornerRadius: 7))
                        .shadow(color: .red.opacity(glow ? 0.9 : 0.4), radius: glow ? 9 : 3)
                    Text(([card.blockNote.isEmpty ? nil : card.blockNote, card.blockedByName.isEmpty ? nil : "İşaretleyen: \(card.blockedByName)"]
                            .compactMap { $0 } + ["tüm hesaplarda geçerli"]).joined(separator: " · "))
                        .font(.caption.weight(.semibold)).foregroundStyle(.red)
                }
            } else if card.blocked {
                Label("ENGELLİ" + (card.blockNote.isEmpty ? "" : " · \(card.blockNote)"), systemImage: "hand.raised.fill")
                    .font(.callout.weight(.bold)).foregroundStyle(.red)
            } else if let line = card.redLine {
                Label("Kırmızı çizgi: \(line)", systemImage: "exclamationmark.octagon.fill").font(.callout.weight(.bold)).foregroundStyle(.red)
            } else if risk.warn {
                Label("ENGELLE önerisi · \(risk.accounts.count) hesapta yazıldı, almadı" + (risk.reason.isEmpty ? "" : " · \(risk.reason)"),
                      systemImage: "exclamationmark.triangle.fill")
                    .font(.caption.weight(.bold)).foregroundStyle(.orange)
            }
            HStack(spacing: 14) {
                metric("\(card.count)", "alım")
                metric(card.totalTry.formatted(.number.precision(.fractionLength(0))) + " ₺", "toplam")
                if let last = card.purchases.map(\.atMs).max() {
                    metric(Date(timeIntervalSince1970: last / 1000).formatted(.relative(presentation: .named)), "son alım")
                }
            }
            history(card)
            if !card.note.isEmpty { Text(card.note).font(.caption).foregroundStyle(.secondary).lineLimit(2) }
        }
    }

    // MARK: - Hatırlatmalar (yalnız kendi eklediklerin)

    @ViewBuilder private var reminders: some View {
        let mine = bridge.currentReminders
        if !mine.isEmpty {
            VStack(alignment: .leading, spacing: 4) {
                ForEach(mine.prefix(3)) { reminder in
                    let late = reminder.dueDate <= Date()
                    HStack(spacing: 6) {
                        Image(systemName: late ? "alarm.waves.left.and.right.fill" : "alarm").foregroundStyle(late ? .red : .orange)
                        Text("\(reminder.note) · \(reminder.dueDate.formatted(.relative(presentation: .named)))")
                            .font(.caption).lineLimit(1)
                        Spacer(minLength: 4)
                        Button { Task { await bridge.completeReminder(reminder.id) } } label: { Image(systemName: "checkmark.circle") }
                            .buttonStyle(.plain).foregroundStyle(.green).help("Tamamlandı")
                    }
                }
            }
        }
    }

    // MARK: - Sohbete uygun hazır metin (yazdığına göre: banka → IBAN, fiyat → liste)

    @ViewBuilder private var suggestions: some View {
        if bridge.currentChat != nil, !bridge.snippetSuggestions.isEmpty {
            VStack(alignment: .leading, spacing: 4) {
                Text("Sohbete uygun").font(.caption2.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(bridge.snippetSuggestions) { snippet in snippetRow(snippet) }
            }
        }
    }

    private func snippetRow(_ snippet: PaydaSnippet) -> some View {
        HStack(spacing: 6) {
            VStack(alignment: .leading, spacing: 0) {
                Text(snippet.displayTitle).font(.caption.weight(.medium)).lineLimit(1)
                Text(snippet.body.replacingOccurrences(of: "\n", with: " ")).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 4)
            copyButton(snippet)
        }
        .padding(6)
        .background(Color.purple.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
    }

    private func copyButton(_ snippet: PaydaSnippet) -> some View {
        Button {
            bridge.copy(snippet)
            copiedID = snippet.id
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { if copiedID == snippet.id { copiedID = nil } }
        } label: {
            Label(copiedID == snippet.id ? "Kopyalandı" : "Kopyala", systemImage: copiedID == snippet.id ? "checkmark" : "doc.on.doc")
                .font(.caption2.weight(.semibold))
        }
        .buttonStyle(.bordered).controlSize(.mini)
        .tint(copiedID == snippet.id ? .green : .purple)
    }

    // MARK: - Düğmeler

    private var actions: some View {
        HStack(spacing: 6) {
            Button { openForm(.touch) } label: { Label("Kaydet…", systemImage: "square.and.pencil") }
                .buttonStyle(.borderedProminent).tint(.purple).controlSize(.small)
                .fixedSize().layoutPriority(1)
                .help("Görüşme olarak açılır; tutar girersen satışa döner")
            if !bridge.snippets.isEmpty {
                Menu {
                    let groups = Dictionary(grouping: bridge.snippets, by: \.category)
                    ForEach(groups.keys.sorted(), id: \.self) { category in
                        Section(category) {
                            ForEach(groups[category] ?? []) { snippet in
                                Button(snippet.displayTitle) { bridge.copy(snippet) }
                            }
                        }
                    }
                    Divider()
                    Button("Hazır Yanıtlar’a ekle (kısayolla)…", action: openImport)
                } label: { Image(systemName: "doc.on.clipboard") }
                    .menuStyle(.borderedButton).menuIndicator(.hidden).controlSize(.small).fixedSize()
                    .help("Payda’daki ortak metinler: seçince panoya kopyalanır")
            }
            if bridge.currentChat?.phone != nil {
                Menu {
                    ForEach(ReminderPreset.allCases, id: \.self) { preset in
                        Button("\(preset.label) sonra") { Task { _ = await bridge.addReminder(due: preset.due(from: Date()), note: "Tekrar yaz") } }
                    }
                    Divider()
                    Button("Notlu hatırlatma…", action: openReminder)
                } label: { Image(systemName: "alarm") }
                    .menuStyle(.borderedButton).menuIndicator(.hidden).controlSize(.small).fixedSize()
                    .help("Hatırlat — bildirim yalnız sana gelir")
            }
            Button(action: openVoice) { Image(systemName: "waveform") }
                .buttonStyle(.bordered).controlSize(.small)
                .help("Sesli mesaj üret (hesabın sesiyle)")
        }
    }

    /// Engel / Dolandırıcı: simge değil, yazılı kırmızı düğme (sahip: "göremedim").
    @ViewBuilder private var dangerActions: some View {
        if bridge.currentChat?.phone != nil {
            let card: PaydaCustomer? = { if case .found(let card) = bridge.customer { return card } else { return nil } }()
            HStack(spacing: 6) {
                // Kart odak almayan pencerede durur: sistem düğmeleri orada griye döner. Renk elle çizilir.
                if card?.fraud != true {
                    Button { openBlock(.fraud) } label: { Label("Dolandırıcı", systemImage: "exclamationmark.shield.fill") }
                        .buttonStyle(CardButtonStyle(color: .red, filled: true)).fixedSize()
                        .help("Dolandırıcı olarak işaretle: numara tüm hesaplarda engellenir, kart kırmızı yanar")
                }
                if card?.blocked == true {
                    Button { openBlock(.unblock) } label: { Label("Engeli kaldır", systemImage: "lock.open") }
                        .buttonStyle(CardButtonStyle(color: .secondary, filled: false)).fixedSize()
                        .help("Payda yalnız yönetici ya da ortağa izin verir")
                } else {
                    Button { openBlock(.block) } label: { Label("Engelle", systemImage: "hand.raised.fill") }
                        .buttonStyle(CardButtonStyle(color: .red, filled: false)).fixedSize()
                        .help("Numarayı tüm hesaplarda engelle")
                }
                Spacer(minLength: 0)
            }
        }
    }

    /// Geçmiş: her alım ve görüşmede HANGİ HESAP, HANGİ BANKA (Sahibin isteği).
    @ViewBuilder private func history(_ card: PaydaCustomer) -> some View {
        let lines = card.history(limit: 4)
        if !lines.isEmpty {
            VStack(alignment: .leading, spacing: 3) {
                Text("Geçmiş").font(.caption2.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(lines) { line in
                    HStack(alignment: .firstTextBaseline, spacing: 5) {
                        Image(systemName: line.kind == .purchase ? "checkmark.circle.fill" : "bubble.left")
                            .font(.caption2).foregroundStyle(line.kind == .purchase ? .green : .secondary)
                        VStack(alignment: .leading, spacing: 0) {
                            Text("\(line.account) · \(line.bankText)")
                                .font(.caption.weight(.medium)).lineLimit(1)
                            Text("\(Date(timeIntervalSince1970: line.atMs / 1000).formatted(.dateTime.day().month(.abbreviated))) · \(line.detail)")
                                .font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                        }
                    }
                }
                if card.purchases.count + card.touches.count > lines.count {
                    Text("+\(card.purchases.count + card.touches.count - lines.count) eski kayıt Payda’da")
                        .font(.caption2).foregroundStyle(.tertiary)
                }
            }
        }
    }

    private func metric(_ value: String, _ label: String) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(value).font(.callout.weight(.semibold).monospacedDigit())
            Text(label).font(.caption2).foregroundStyle(.secondary)
        }
    }
}

/// Pencere etkin olmasa da rengini koruyan düğme (dolu: beyaz yazı renkli zemin; boş: renkli yazı ve kenar).
private struct CardButtonStyle: ButtonStyle {
    var color: Color
    var filled: Bool

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.callout.weight(.semibold))
            .foregroundStyle(filled ? Color.white : color)
            .padding(.horizontal, 10).padding(.vertical, 4)
            .background(RoundedRectangle(cornerRadius: 6, style: .continuous)
                .fill(filled ? color.opacity(configuration.isPressed ? 0.7 : 1) : color.opacity(configuration.isPressed ? 0.18 : 0.08)))
            .overlay(RoundedRectangle(cornerRadius: 6, style: .continuous).strokeBorder(color.opacity(filled ? 0 : 0.55), lineWidth: 1))
            .contentShape(Rectangle())
    }
}

private struct CardSizeKey: PreferenceKey {
    static let defaultValue = CGSize.zero
    static func reduce(value: inout CGSize, nextValue: () -> CGSize) { value = nextValue() }
}

enum PaydaFormMode { case sale, touch }

enum PaydaBlockMode { case block, fraud, unblock }
