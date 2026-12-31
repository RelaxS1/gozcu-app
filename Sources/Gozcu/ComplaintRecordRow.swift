import SwiftUI

struct ComplaintRecordRow: View {
    let record: ComplaintRecord
    @ObservedObject var tracker: ComplaintTrackerStore
    let completedArea: Bool
    let edit: () -> Void
    @State private var showingDelete = false
    @State private var showingHistory = false

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top, spacing: 12) {
                VStack(alignment: .leading, spacing: 5) {
                    Text(record.title).font(.system(size: 15, weight: .semibold))
                    if let url = URL(string: record.url) {
                        Link(record.url, destination: url)
                            .font(.system(size: 12)).foregroundStyle(Color.cyan.opacity(0.9))
                            .lineLimit(1).truncationMode(.middle)
                    }
                }
                Spacer(minLength: 10)
                Label(record.status.title, systemImage: record.status == .banned ? "checkmark.seal.fill" : "circle.fill")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(statusColor)
                    .padding(.horizontal, 9).padding(.vertical, 5)
                    .background(statusColor.opacity(0.13), in: Capsule())
            }

            if !record.reason.isEmpty {
                Text(record.reason).font(.system(size: 13)).foregroundStyle(.secondary).lineLimit(3)
            }

            HStack(spacing: 7) {
                if !record.senderAccount.isEmpty { badge(record.senderAccount, symbol: "envelope") }
                badge(record.linkState.title, symbol: linkSymbol, color: linkColor)
                if let nextCheck = record.nextCheckAt, !record.status.isCompleted {
                    let due = Calendar.current.startOfDay(for: nextCheck) <= Calendar.current.startOfDay(for: Date())
                    badge(due ? "Kontrol zamanı" : "Kontrol: \(nextCheck.formatted(date: .abbreviated, time: .omitted))",
                          symbol: "calendar", color: due ? .orange : .secondary)
                }
            }

            HStack(spacing: 5) {
                Text("Kayıt: \(record.createdAt.formatted(date: .abbreviated, time: .shortened))")
                if let sentAt = record.sentAt { Text("· Gönderim: \(sentAt.formatted(date: .abbreviated, time: .shortened))") }
                if let checkedAt = record.checkedAt { Text("· Kontrol: \(checkedAt.formatted(date: .abbreviated, time: .shortened))") }
            }
            .font(.system(size: 11)).foregroundStyle(.tertiary)

            if !record.notes.isEmpty {
                Text(record.notes).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(3)
            }

            HStack(spacing: 7) {
                if completedArea {
                    Button("Aktiflere taşı") { tracker.reopen(record.id) }
                        .buttonStyle(.bordered)
                } else {
                    Button(record.sentAt == nil ? "E-posta gönderdim" : "Gönderildi ✓") {
                        tracker.markSent(record.id)
                    }
                    .buttonStyle(.bordered)
                    .tint(HubSection.complaints.tint)
                    Button("Hâlâ yayında") { tracker.markLink(record.id, state: .present) }
                        .buttonStyle(.bordered)
                    Button("Kaldırıldı / açılmıyor") { tracker.markLink(record.id, state: .unavailable) }
                        .buttonStyle(.bordered)
                    Button("Banlandı · tamamla") { tracker.markBanned(record.id) }
                        .buttonStyle(.borderedProminent)
                        .tint(HubSection.complaints.tint)
                }
                if record.checks.count > 1 {
                    Button("\(record.checks.count) kontrol") { showingHistory.toggle() }
                        .buttonStyle(.borderless).foregroundStyle(.secondary)
                }
                Spacer(minLength: 2)
                Button("Düzenle", systemImage: "pencil", action: edit)
                    .labelStyle(.iconOnly).buttonStyle(.borderless).help("Kaydı düzenle")
                Button("Sil", systemImage: "trash") { showingDelete = true }
                    .labelStyle(.iconOnly).buttonStyle(.borderless).foregroundStyle(.secondary).help("Kaydı sil")
            }

            if showingHistory {
                VStack(alignment: .leading, spacing: 4) {
                    ForEach(record.checks.reversed()) { check in
                        Label("\(check.state.title) · \(check.checkedAt.formatted(date: .abbreviated, time: .shortened))",
                              systemImage: check.state == .present ? "eye" : "eye.slash")
                            .font(.system(size: 11)).foregroundStyle(.secondary)
                    }
                }
                .padding(.top, 3)
            }
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Theme.cardFill, in: RoundedRectangle(cornerRadius: Theme.corner, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: Theme.corner, style: .continuous).strokeBorder(Theme.cardStroke))
        .confirmationDialog("Bu kaydı sil?", isPresented: $showingDelete, titleVisibility: .visible) {
            Button("Kaydı sil", role: .destructive) { tracker.delete(record.id) }
            Button("Vazgeç", role: .cancel) { }
        }
    }

    private var statusColor: Color {
        switch record.status {
        case .draft: .secondary
        case .waiting: .orange
        case .banned, .resolved: .green
        case .closed: .secondary
        }
    }

    private var linkSymbol: String {
        switch record.linkState {
        case .unknown: "questionmark.circle"
        case .present: "eye"
        case .unavailable: "eye.slash"
        }
    }

    private var linkColor: Color {
        switch record.linkState {
        case .unknown: .secondary
        case .present: .orange
        case .unavailable: .green
        }
    }

    private func badge(_ text: String, symbol: String, color: Color = .secondary) -> some View {
        Label(text, systemImage: symbol)
            .font(.system(size: 11, weight: .medium))
            .foregroundStyle(color)
            .padding(.horizontal, 8).padding(.vertical, 5)
            .background(color.opacity(0.1), in: Capsule())
    }
}
