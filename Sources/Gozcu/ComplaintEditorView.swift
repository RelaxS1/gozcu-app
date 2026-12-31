import SwiftUI

struct ComplaintEditorView: View {
    @ObservedObject var tracker: ComplaintTrackerStore
    @Environment(\.dismiss) private var dismiss
    private let isEditing: Bool
    @State private var record: ComplaintRecord
    @State private var profileURLsText: String
    @State private var hasNextCheck: Bool
    @State private var nextCheckDate: Date
    @State private var validationMessage = ""

    init(tracker: ComplaintTrackerStore, existing: ComplaintRecord?) {
        self.tracker = tracker
        isEditing = existing != nil
        let value = existing ?? ComplaintRecord()
        _record = State(initialValue: value)
        _profileURLsText = State(initialValue: value.profileEntries.map(\.url).joined(separator: "\n"))
        _hasNextCheck = State(initialValue: value.nextCheckAt != nil)
        _nextCheckDate = State(initialValue: value.nextCheckAt ?? Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date())
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(isEditing ? "Kaydı düzenle" : "Yeni kayıt")
                    .font(.system(size: 18, weight: .semibold))
                Spacer()
                Button("Vazgeç") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Kaydı sakla", action: save)
                    .buttonStyle(.borderedProminent).tint(HubSection.complaints.tint)
                    .keyboardShortcut(.defaultAction)
            }
            .padding(18)

            Form {
                Section("Bildirim") {
                    TextField("Başlık", text: $record.title, prompt: Text("Örn. İlan sayfası"))
                    TextField("İlan bağlantısı / numarası", text: Binding(
                        get: { record.listingReference ?? "" },
                        set: { record.listingReference = $0 }
                    ), prompt: Text("İlan bağlantısı veya numarası"))
                    if let duplicate = duplicateListingRecord {
                        Label("Bu ilan daha önce kaydedilmiş: \(duplicate.title)", systemImage: "exclamationmark.triangle.fill")
                            .font(.system(size: 12, weight: .medium)).foregroundStyle(.orange)
                    }
                    VStack(alignment: .leading, spacing: 5) {
                        Text("Profil bağlantıları")
                        TextEditor(text: $profileURLsText)
                            .frame(minHeight: 76)
                            .overlay(alignment: .topLeading) {
                                if profileURLsText.isEmpty {
                                    Text("Her satıra bir bağlantı")
                                        .foregroundStyle(.tertiary)
                                        .padding(.leading, 5).padding(.top, 8)
                                        .allowsHitTesting(false)
                                }
                            }
                    }
                    Picker("Gönderen hesap", selection: $record.senderAccount) {
                        Text("Hesap seçilmedi").tag("")
                        ForEach(tracker.accounts, id: \.self) { Text($0).tag($0) }
                    }
                    Picker("Durum", selection: $record.status) {
                        ForEach(ComplaintStatus.allCases) { Text($0.title).tag($0) }
                    }
                    VStack(alignment: .leading, spacing: 5) {
                        Text("Gerekçe")
                        TextEditor(text: $record.reason).frame(minHeight: 70)
                    }
                    VStack(alignment: .leading, spacing: 5) {
                        Text("E-postada yazdığım")
                        TextEditor(text: Binding(
                            get: { record.emailBody ?? "" },
                            set: { record.emailBody = $0 }
                        )).frame(minHeight: 95)
                    }
                }
                Section("Takip") {
                    Toggle("Sonraki kontrol gününü belirle", isOn: $hasNextCheck)
                    if hasNextCheck {
                        DatePicker("Kontrol günü", selection: $nextCheckDate, displayedComponents: .date)
                    }
                    VStack(alignment: .leading, spacing: 5) {
                        Text("Notlar / yanıt özeti")
                        TextEditor(text: $record.notes).frame(minHeight: 65)
                    }
                    LabeledContent("Kayıt oluşturuldu", value: record.createdAt.formatted(date: .abbreviated, time: .shortened))
                    if let sentAt = record.sentAt {
                        LabeledContent("Gönderim zamanı", value: sentAt.formatted(date: .abbreviated, time: .shortened))
                    }
                }
            }
            .formStyle(.grouped)
            if !validationMessage.isEmpty {
                Text(validationMessage).font(.system(size: 12)).foregroundStyle(.red).padding(.horizontal, 18).padding(.bottom, 8)
            }
        }
        .frame(minWidth: 560, minHeight: 580)
    }

    private var duplicateListingRecord: ComplaintRecord? {
        guard let reference = record.listingReference else { return nil }
        return tracker.duplicateListing(reference, excluding: record.id)
    }

    private func save() {
        guard !record.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            validationMessage = "Başlık gerekli."
            return
        }
        let listing = record.listingReference?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if listing.isEmpty && !isEditing {
            validationMessage = "İlan bağlantısı veya numarası gerekli."
            return
        }
        if let duplicateListingRecord {
            validationMessage = "Bu ilan zaten “\(duplicateListingRecord.title)” kaydında var. Aynı ilan için yeni kayıt oluşturma."
            return
        }
        let rawURLs = profileURLsText.split(whereSeparator: \.isNewline).map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        guard !rawURLs.isEmpty else {
            validationMessage = "En az bir profil bağlantısı yaz."
            return
        }
        var normalized: [String] = []
        for raw in rawURLs {
            guard let url = URL(string: raw), ["http", "https"].contains(url.scheme?.lowercased() ?? ""), url.host != nil else {
                validationMessage = "Her satıra geçerli bir http veya https bağlantısı yaz."
                return
            }
            let value = url.absoluteString
            if !normalized.contains(where: { $0.caseInsensitiveCompare(value) == .orderedSame }) { normalized.append(value) }
        }
        let old = Dictionary(uniqueKeysWithValues: record.profileEntries.map { ($0.url, $0) })
        record.profiles = normalized.map { url in
            if let prior = old[url] { return prior }
            return ComplaintProfile(url: url)
        }
        if let first = record.profiles?.first {
            record.url = first.url
            record.linkState = first.linkState
            record.checkedAt = first.checkedAt
            record.checks = first.checks
        }
        record.title = record.title.trimmingCharacters(in: .whitespacesAndNewlines)
        record.listingReference = listing.isEmpty ? nil : listing
        record.emailBody = record.emailBody?.trimmingCharacters(in: .whitespacesAndNewlines)
        record.nextCheckAt = hasNextCheck ? Calendar.current.startOfDay(for: nextCheckDate) : nil
        tracker.save(record)
        dismiss()
    }
}
