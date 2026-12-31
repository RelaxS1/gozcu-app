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
    var status: ComplaintStatus = .draft
    var linkState: ComplaintLinkState = .unknown
    var createdAt = Date()
    var sentAt: Date?
    var checkedAt: Date?
    var nextCheckAt: Date?
    var checks: [ComplaintCheck] = []
    var updatedAt = Date()
}
