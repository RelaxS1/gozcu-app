import Foundation

struct ComplaintCheck: Codable, Identifiable, Equatable {
    var id = UUID()
    var state: ComplaintLinkState
    var checkedAt: Date
}

struct ComplaintRecord: Codable, Identifiable, Equatable {
    var id = UUID()
    var title = ""
    var url = ""
    var senderAccount = ""
    var reason = ""
    var notes = ""
    var listingReference: String?
    var emailBody: String?
    var status: ComplaintStatus = .draft
    var linkState: ComplaintLinkState = .unknown
    var createdAt = Date()
    var sentAt: Date?
    var checkedAt: Date?
    var nextCheckAt: Date?
    var checks: [ComplaintCheck] = []
    var updatedAt = Date()
    var profiles: [ComplaintProfile]?

    var profileEntries: [ComplaintProfile] {
        if let profiles, !profiles.isEmpty { return profiles }
        guard !url.isEmpty else { return [] }
        return [ComplaintProfile(id: id, url: url, linkState: linkState, checkedAt: checkedAt, checks: checks)]
    }

    var isCompleted: Bool {
        status.isCompleted || (!profileEntries.isEmpty && profileEntries.allSatisfy { $0.linkState == .banned })
    }

    var displayStatus: String {
        if status.isCompleted { return status.title }
        return isCompleted ? "Tamamlandı" : status.title
    }
}
