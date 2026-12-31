import SwiftUI

struct ComplaintTrackerPage: View {
    @ObservedObject var tracker: ComplaintTrackerStore
    @State private var completedArea = false
    @State private var search = ""
    @State private var showingEditor = false
    @State private var showingAccounts = false
    @State private var editingRecord: ComplaintRecord?

    private var visibleRecords: [ComplaintRecord] {
        let source = completedArea ? tracker.completedRecords : tracker.activeRecords
        let query = search.trimmingCharacters(in: .whitespacesAndNewlines)
        let matching = query.isEmpty ? source : source.filter {
            [$0.title, $0.url, $0.profileEntries.map(\.url).joined(separator: " "), $0.senderAccount, $0.reason, $0.notes]
                .contains { $0.localizedCaseInsensitiveContains(query) }
        }
        return matching.sorted { lhs, rhs in
            if !completedArea {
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
                Picker("Kayıt alanı", selection: $completedArea) {
                    Text("Aktif işler · \(tracker.activeRecords.count)").tag(false)
                    Text("Tamamlanan işler · \(tracker.completedRecords.count)").tag(true)
                }
                .pickerStyle(.segmented)
                .frame(maxWidth: 420)
                Spacer()
                HStack(spacing: 7) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Kayıt ara", text: $search).textFieldStyle(.plain)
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
                            search.isEmpty ? (completedArea ? "Henüz tamamlanan iş yok" : "Henüz kayıt yok") : "Eşleşen kayıt yok",
                            systemImage: search.isEmpty ? (completedArea ? "checkmark.circle" : "tray") : "magnifyingglass",
                            description: Text(search.isEmpty && !completedArea ? "Yeni kayıt ile ilk bildirimi ekle." : "")
                        )
                        .padding(.top, 45)
                    } else {
                        ForEach(visibleRecords) { record in
                            ComplaintRecordRow(record: record, tracker: tracker, completedArea: completedArea,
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
