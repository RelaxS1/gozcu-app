import Foundation

enum ComplaintStatus: String, CaseIterable, Codable, Identifiable {
    case draft
    case waiting
    case banned
    case resolved
    case closed

    var id: Self { self }

    var title: String {
        switch self {
        case .draft: "Gönderilecek"
        case .waiting: "Yanıt bekleniyor"
        case .banned: "Banlandı"
        case .resolved: "Çözüldü"
        case .closed: "Kapandı"
        }
    }

    var isCompleted: Bool { self == .banned || self == .resolved || self == .closed }
}

enum ComplaintLinkState: String, Codable {
    case unknown
    case present
    case unavailable
    case banned

    var title: String {
        switch self {
        case .unknown: "Kontrol edilmedi"
        case .present: "Hâlâ yayında"
        case .unavailable: "Kaldırıldı / açılamıyor"
        case .banned: "Banlandı"
        }
    }

    var isTerminal: Bool { self == .unavailable || self == .banned }
}
