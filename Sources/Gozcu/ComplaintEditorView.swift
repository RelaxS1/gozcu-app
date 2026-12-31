import SwiftUI

struct ComplaintEditorView: View {
    @ObservedObject var tracker: ComplaintTrackerStore
    @Environment(\.dismiss) private var dismiss
    private let isEditing: Bool
    @State private var record: ComplaintRecord
    @State private var hasNextCheck: Bool
    @State private var nextCheckDate: Date
    @State private var validationMessage = ""

    init(tracker: ComplaintTrackerStore, existing: ComplaintRecord?) {
        self.tracker = tracker
        isEditing = existing != nil
        let value = existing ?? ComplaintRecord()
        _record = State(initialValue: value)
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
                    TextField("Bağlantı", text: $record.url, prompt: Text("https://…"))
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
                    if let checkedAt = record.checkedAt {
                        LabeledContent("Son bağlantı kontrolü", value: checkedAt.formatted(date: .abbreviated, time: .shortened))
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

    private func save() {
        guard !record.title.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            validationMessage = "Başlık gerekli."
            return
        }
        guard let url = URL(string: record.url), ["http", "https"].contains(url.scheme?.lowercased() ?? "") else {
            validationMessage = "Geçerli bir http veya https bağlantısı yaz."
            return
        }
        record.title = record.title.trimmingCharacters(in: .whitespacesAndNewlines)
        record.url = url.absoluteString
        record.nextCheckAt = hasNextCheck ? Calendar.current.startOfDay(for: nextCheckDate) : nil
        tracker.save(record)
        dismiss()
    }
}
