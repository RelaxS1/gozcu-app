import SwiftUI

struct ComplaintRecordRow: View {
    let record: ComplaintRecord
    @ObservedObject var tracker: ComplaintTrackerStore
    let completedArea: Bool
    let profiles: [ComplaintProfile]
    let edit: () -> Void
    @State private var showingDelete = false

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .top, spacing: 12) {
                Text(record.title).font(.system(size: 15, weight: .semibold))
                Spacer(minLength: 10)
                Label(shownStatus, systemImage: (record.isCompleted || completedArea) ? "checkmark.seal.fill" : "circle.fill")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle((record.isCompleted || completedArea) ? .green : statusColor(record.status))
                    .padding(.horizontal, 9).padding(.vertical, 5)
                    .background(((record.isCompleted || completedArea) ? Color.green : statusColor(record.status)).opacity(0.13), in: Capsule())
            }

            if !record.reason.isEmpty {
                Text(record.reason).font(.system(size: 13)).foregroundStyle(.secondary).lineLimit(3)
            }

            VStack(alignment: .leading, spacing: 8) {
                ForEach(profiles) { profile in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack(alignment: .top, spacing: 8) {
                            if let url = URL(string: profile.url) {
                                Link(profile.url, destination: url)
                                    .font(.system(size: 12)).foregroundStyle(Color.cyan.opacity(0.9))
                                    .lineLimit(1).truncationMode(.middle)
                            }
                            Spacer(minLength: 4)
                            badge(profile.linkState.title, symbol: linkSymbol(profile.linkState), color: linkColor(profile.linkState))
                        }
                        if let checkedAt = profile.checkedAt {
                            Text("Kontrol: \(checkedAt.formatted(date: .abbreviated, time: .shortened))")
                                .font(.system(size: 10)).foregroundStyle(.tertiary)
                        }
                        if !completedArea {
                            HStack(spacing: 6) {
                                Button("Hâlâ yayında") { tracker.markProfile(recordID: record.id, profileID: profile.id, state: .present) }
                                    .buttonStyle(.bordered)
                                Button("Kaldırıldı / açılmıyor") { tracker.markProfile(recordID: record.id, profileID: profile.id, state: .unavailable) }
                                    .buttonStyle(.bordered)
                                Button("Banlandı") { tracker.markProfile(recordID: record.id, profileID: profile.id, state: .banned) }
                                    .buttonStyle(.bordered).tint(HubSection.complaints.tint)
                                if profile.checks.count > 1 {
                                    Text("\(profile.checks.count) kontrol").font(.system(size: 10)).foregroundStyle(.secondary)
                                }
                            }
                        }
                        if !profile.checks.isEmpty {
                            DisclosureGroup("Kontrol geçmişi (\(profile.checks.count))") {
                                ForEach(profile.checks.reversed()) { check in
                                    Label("\(check.state.title) · \(check.checkedAt.formatted(date: .abbreviated, time: .shortened))",
                                          systemImage: check.state == .present ? "eye" : (check.state == .banned ? "checkmark.seal.fill" : "eye.slash"))
                                        .font(.system(size: 11)).foregroundStyle(.secondary)
                                }
                            }
                            .font(.system(size: 11)).foregroundStyle(.secondary)
                        }
                    }
                    .padding(9)
                    .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
                }
            }

            HStack(spacing: 7) {
                if !record.senderAccount.isEmpty { badge(record.senderAccount, symbol: "envelope") }
                if let listing = record.listingReference, !listing.isEmpty {
                    if let url = URL(string: listing), ["http", "https"].contains(url.scheme?.lowercased() ?? "") {
                        Link("İlan: \(listing)", destination: url).font(.system(size: 11)).lineLimit(1).truncationMode(.middle)
                    } else {
                        badge("İlan: \(listing)", symbol: "tag")
                    }
                }
                if let nextCheck = record.nextCheckAt, !record.isCompleted {
                    let due = Calendar.current.startOfDay(for: nextCheck) <= Calendar.current.startOfDay(for: Date())
                    badge(due ? "Kontrol zamanı" : "Kontrol: \(nextCheck.formatted(date: .abbreviated, time: .omitted))",
                          symbol: "calendar", color: due ? .orange : .secondary)
                }
            }

            HStack(spacing: 5) {
                Text("Kayıt: \(record.createdAt.formatted(date: .abbreviated, time: .shortened))")
                if let sentAt = record.sentAt { Text("· Gönderim: \(sentAt.formatted(date: .abbreviated, time: .shortened))") }
            }
            .font(.system(size: 11)).foregroundStyle(.tertiary)

            if !record.notes.isEmpty {
                Text(record.notes).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(3)
            }
            if let emailBody = record.emailBody, !emailBody.isEmpty {
                DisclosureGroup("E-postada yazdığım") {
                    Text(emailBody).font(.system(size: 12)).textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading).padding(.top, 4)
                }
                .font(.system(size: 12, weight: .medium))
            }

            HStack(spacing: 7) {
                if completedArea {
                    Button("Aktiflere taşı") { tracker.reopen(record.id) }.buttonStyle(.bordered)
                } else {
                    Button(record.sentAt == nil ? "E-posta gönderdim" : "Gönderildi ✓") { tracker.markSent(record.id) }
                        .buttonStyle(.bordered).tint(HubSection.complaints.tint)
                    Button("Tüm vakayı tamamla") { tracker.markBanned(record.id) }
                        .buttonStyle(.borderedProminent).tint(HubSection.complaints.tint)
                }
                Spacer(minLength: 2)
                Button("Düzenle", systemImage: "pencil", action: edit)
                    .labelStyle(.iconOnly).buttonStyle(.borderless).help("Kaydı düzenle")
                Button("Sil", systemImage: "trash") { showingDelete = true }
                    .labelStyle(.iconOnly).buttonStyle(.borderless).foregroundStyle(.secondary).help("Kaydı sil")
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

    private var shownStatus: String {
        completedArea && !record.status.isCompleted ? "Banlandı" : record.displayStatus
    }

    private func statusColor(_ status: ComplaintStatus) -> Color {
        switch status {
        case .draft: .secondary
        case .waiting: .orange
        case .banned, .resolved: .green
        case .closed: .secondary
        }
    }

    private func linkSymbol(_ state: ComplaintLinkState) -> String {
        switch state {
        case .unknown: "questionmark.circle"
        case .present: "eye"
        case .unavailable: "eye.slash"
        case .banned: "checkmark.seal.fill"
        }
    }

    private func linkColor(_ state: ComplaintLinkState) -> Color {
        switch state {
        case .unknown: .secondary
        case .present: .orange
        case .unavailable, .banned: .green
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
