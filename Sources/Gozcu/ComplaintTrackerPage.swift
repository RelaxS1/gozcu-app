import SwiftUI

struct ComplaintTrackerPage: View {
    @ObservedObject var tracker: ComplaintTrackerStore
    @State private var selectedArea = 0
    @State private var search = ""
    @State private var showingEditor = false
    @State private var showingAccounts = false
    @State private var editingRecord: ComplaintRecord?

    private var visibleRecords: [ComplaintRecord] {
        let source: [ComplaintRecord]
        switch selectedArea {
        case 1: source = tracker.reviewedRecords
        case 2: source = tracker.completedRecords
        default: source = tracker.activeRecords
        }
        let query = search.trimmingCharacters(in: .whitespacesAndNewlines)
        let matching = query.isEmpty ? source : source.filter {
            [$0.title, $0.url, $0.profileEntries.map(\.url).joined(separator: " "), $0.listingReference ?? "",
             $0.senderAccount, $0.reason, $0.emailBody ?? "", $0.notes]
                .contains { $0.localizedCaseInsensitiveContains(query) }
        }
        return matching.sorted { lhs, rhs in
            if selectedArea == 0 {
                let lhsDue = lhs.nextCheckAt.map { Calendar.current.startOfDay(for: $0) <= Calendar.current.startOfDay(for: Date()) } ?? false
                let rhsDue = rhs.nextCheckAt.map { Calendar.current.startOfDay(for: $0) <= Calendar.current.startOfDay(for: Date()) } ?? false
                if lhsDue != rhsDue { return lhsDue }
            }
            return lhs.updatedAt > rhs.updatedAt
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            PageHeader(section: .complaints) {
                HStack(spacing: 8) {
                    Button("Gönderen hesaplar") { showingAccounts = true }
                        .buttonStyle(.bordered)
                    Button { edit(nil) } label: { Label("Yeni kayıt", systemImage: "plus") }
                        .buttonStyle(.borderedProminent)
                        .tint(HubSection.complaints.tint)
                }
            }
            .padding(.horizontal, Theme.pagePadding)
            .padding(.top, Theme.pagePadding)

            HStack(spacing: 10) {
                metric("Toplam", tracker.records.count, tint: HubSection.complaints.tint)
                metric("Gönderilecek", tracker.activeRecords.filter { $0.status == .draft }.count)
                metric("Kontrol zamanı", tracker.dueRecords.count, tint: tracker.dueRecords.isEmpty ? .secondary : .orange)
                metric("Tamamlandı", tracker.completedRecords.count, tint: .green)
            }
            .padding(.horizontal, Theme.pagePadding)
            .padding(.top, 18)

            HStack(spacing: 12) {
                Picker("Kayıt alanı", selection: $selectedArea) {
                    Text("Aktif · \(tracker.activeRecords.count)").tag(0)
                    Text("Kontrol edildi · \(tracker.reviewedRecords.count)").tag(1)
                    Text("Tamamlanan · \(tracker.completedRecords.count)").tag(2)
                }
                .pickerStyle(.segmented)
                .frame(maxWidth: 420)
                Spacer()
                HStack(spacing: 7) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Kayıt / ilan ara", text: $search).textFieldStyle(.plain)
                }
                .padding(.horizontal, 10).padding(.vertical, 8)
                .background(Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
                .frame(width: 235)
            }
            .padding(.horizontal, Theme.pagePadding)
            .padding(.top, 18)
            .padding(.bottom, 12)

            ScrollView {
                LazyVStack(spacing: 10) {
                    if visibleRecords.isEmpty {
                        ContentUnavailableView(
                            search.isEmpty ? emptyTitle : "Eşleşen kayıt yok",
                            systemImage: search.isEmpty ? (selectedArea == 2 ? "checkmark.circle" : "tray") : "magnifyingglass",
                            description: Text(search.isEmpty && selectedArea == 0 ? "Yeni kayıt ile ilk bildirimi ekle." : "")
                        )
                        .padding(.top, 45)
                    } else {
                        ForEach(visibleRecords) { record in
                            ComplaintRecordRow(record: record, tracker: tracker, completedArea: selectedArea == 2,
                                               profiles: profiles(for: record),
                                               edit: { edit(record) })
                        }
                    }
                }
                .padding(.horizontal, Theme.pagePadding)
                .padding(.bottom, Theme.pagePadding)
            }
            .scrollContentBackground(.hidden)
        }
        .sheet(isPresented: $showingEditor, onDismiss: { editingRecord = nil }) {
            ComplaintEditorView(tracker: tracker, existing: editingRecord)
        }
        .sheet(isPresented: $showingAccounts) {
            ComplaintAccountsView(tracker: tracker)
        }
    }

    private func edit(_ record: ComplaintRecord?) {
        editingRecord = record
        showingEditor = true
    }

    private var emptyTitle: String {
        switch selectedArea {
        case 1: "Kontrol edilmiş banlanmayan profil yok"
        case 2: "Henüz tamamlanan iş yok"
        default: "Henüz aktif kayıt yok"
        }
    }

    private func profiles(for record: ComplaintRecord) -> [ComplaintProfile] {
        switch selectedArea {
        case 1: record.profileEntries.filter { $0.linkState == .present || $0.linkState == .unavailable }
        case 2:
            if record.status.isCompleted { record.profileEntries }
            else { record.profileEntries.filter { $0.linkState == .banned } }
        default: record.profileEntries.filter { $0.linkState == .unknown }
        }
    }

    private func metric(_ title: String, _ value: Int, tint: Color = .primary) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(title).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
            Text(value.formatted()).font(.system(size: 21, weight: .semibold, design: .rounded)).foregroundStyle(tint)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 14).padding(.vertical, 11)
        .background(Theme.cardFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
        .overlay(RoundedRectangle(cornerRadius: Theme.smallCorner).strokeBorder(Theme.cardStroke))
    }
}
