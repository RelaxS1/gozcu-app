import Foundation

struct ComplaintProfile: Codable, Identifiable, Equatable {
    var id = UUID()
    var url: String
    var linkState: ComplaintLinkState = .unknown
    var checkedAt: Date?
    var checks: [ComplaintCheck] = []
}
