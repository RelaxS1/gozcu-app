import Foundation
import Combine

@MainActor
final class ComplaintTrackerStore: ObservableObject {
    @Published private(set) var records: [ComplaintRecord]
    @Published private(set) var accounts: [String]

    private let defaults: UserDefaults
    private let recordsKey = "Gozcu.ComplaintTracker.records.v1"
    private let accountsKey = "Gozcu.ComplaintTracker.accounts.v1"

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        if let data = defaults.data(forKey: recordsKey),
           let decoded = try? JSONDecoder().decode([ComplaintRecord].self, from: data) {
            records = decoded
        } else {
            records = []
        }
        accounts = defaults.stringArray(forKey: accountsKey) ?? []
    }

    var activeRecords: [ComplaintRecord] { records.filter { !$0.status.isCompleted } }
    var completedRecords: [ComplaintRecord] { records.filter { $0.status.isCompleted } }

    var dueRecords: [ComplaintRecord] {
        let startOfToday = Calendar.current.startOfDay(for: Date())
        return activeRecords.filter { $0.nextCheckAt.map { $0 <= startOfToday } ?? false }
    }

    func save(_ record: ComplaintRecord) {
        var value = record
        value.updatedAt = Date()
        if let index = records.firstIndex(where: { $0.id == value.id }) {
            records[index] = value
        } else {
            records.insert(value, at: 0)
        }
        persist()
    }

    func markSent(_ id: UUID) {
        update(id) {
            if $0.sentAt == nil { $0.sentAt = Date() }
            $0.status = .waiting
        }
    }

    func markLink(_ id: UUID, state: ComplaintLinkState) {
        update(id) {
            let now = Date()
            $0.linkState = state
            $0.checkedAt = now
            $0.checks.append(ComplaintCheck(state: state, checkedAt: now))
        }
    }

    func markBanned(_ id: UUID) { update(id) { $0.status = .banned } }

    func reopen(_ id: UUID) {
        update(id) { $0.status = $0.sentAt == nil ? .draft : .waiting }
    }

    func delete(_ id: UUID) {
        records.removeAll { $0.id == id }
        persist()
    }

    @discardableResult
    func addAccount(_ rawValue: String) -> Bool {
        let value = rawValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard value.contains("@"), !accounts.contains(where: { $0.caseInsensitiveCompare(value) == .orderedSame }) else {
            return false
        }
        accounts.append(value)
        accounts.sort { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }
        defaults.set(accounts, forKey: accountsKey)
        objectWillChange.send()
        return true
    }

    func removeAccount(_ account: String) {
        accounts.removeAll { $0 == account }
        defaults.set(accounts, forKey: accountsKey)
        objectWillChange.send()
    }

    private func update(_ id: UUID, _ change: (inout ComplaintRecord) -> Void) {
        guard let index = records.firstIndex(where: { $0.id == id }) else { return }
        change(&records[index])
        records[index].updatedAt = Date()
        persist()
    }

    private func persist() {
        guard let data = try? JSONEncoder().encode(records) else { return }
        defaults.set(data, forKey: recordsKey)
        objectWillChange.send()
    }
}
