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

    var activeRecords: [ComplaintRecord] {
        records.filter { !$0.status.isCompleted && $0.profileEntries.contains { $0.linkState == .unknown } }
    }

    var reviewedRecords: [ComplaintRecord] {
        records.filter { !$0.status.isCompleted && $0.profileEntries.contains { $0.linkState == .present || $0.linkState == .unavailable } }
    }

    var completedRecords: [ComplaintRecord] {
        records.filter { $0.status.isCompleted || $0.profileEntries.contains { $0.linkState == .banned } }
    }

    var totalProfileCount: Int {
        records.reduce(0) { $0 + $1.profileEntries.count }
    }

    var bannedProfileCount: Int {
        records.reduce(0) { total, record in
            total + (record.status == .banned
                ? record.profileEntries.count
                : record.profileEntries.filter { $0.linkState == .banned }.count)
        }
    }

    var waitingProfileCount: Int { max(0, totalProfileCount - bannedProfileCount) }

    func duplicateListing(_ reference: String, excluding recordID: UUID? = nil) -> ComplaintRecord? {
        let key = listingKey(reference)
        guard !key.isEmpty else { return nil }
        return records.first { record in
            record.id != recordID && record.listingReference.map(listingKey) == key
        }
    }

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
        guard let record = records.first(where: { $0.id == id }),
              let first = record.profileEntries.first else { return }
        markProfile(recordID: id, profileID: first.id, state: state)
    }

    func markProfile(recordID: UUID, profileID: UUID, state: ComplaintLinkState) {
        guard let index = records.firstIndex(where: { $0.id == recordID }) else { return }
        var profiles = records[index].profileEntries
        guard let profileIndex = profiles.firstIndex(where: { $0.id == profileID }) else { return }
        let now = Date()
        profiles[profileIndex].linkState = state
        profiles[profileIndex].checkedAt = now
        profiles[profileIndex].checks.append(ComplaintCheck(state: state, checkedAt: now))
        records[index].profiles = profiles
        if let first = profiles.first {
            records[index].url = first.url
            records[index].linkState = first.linkState
            records[index].checkedAt = first.checkedAt
            records[index].checks = first.checks
        }
        records[index].updatedAt = now
        persist()
    }

    func markBanned(_ id: UUID) { update(id) { $0.status = .banned } }

    func reopen(_ id: UUID) {
        update(id) {
            $0.status = $0.sentAt == nil ? .draft : .waiting
            $0.profiles = $0.profileEntries.map {
                ComplaintProfile(id: $0.id, url: $0.url, linkState: .unknown, checks: $0.checks)
            }
            $0.linkState = .unknown
            $0.checkedAt = nil
        }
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

    private func listingKey(_ raw: String) -> String {
        let value = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty else { return "" }
        guard var components = URLComponents(string: value),
              let scheme = components.scheme?.lowercased(), ["http", "https"].contains(scheme),
              let host = components.host?.lowercased() else { return value.lowercased() }
        components.scheme = scheme
        components.host = host
        components.query = nil
        components.fragment = nil
        var path = components.path
        while path.count > 1 && path.hasSuffix("/") { path.removeLast() }
        components.path = path
        return components.string?.lowercased() ?? value.lowercased()
    }
}
