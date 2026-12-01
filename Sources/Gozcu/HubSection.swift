import SwiftUI

enum HubSection: String, CaseIterable, Identifiable {
    case home, tasks, translation, video, replies, repeater, access, payda, permissions

    var id: Self { self }

    static var tools: [Self] { allCases.filter { $0 != .home && $0 != .permissions } }

    /// Eski adlar (komut satırı ve kayıtlı tercihler) yeni bölümlere eşlenir.
    static func resolve(_ raw: String) -> Self? {
        if let section = Self(rawValue: raw) { return section }
        return raw == "roblox" ? .access : nil
    }

    var title: String { presentation.title }
    var symbol: String { presentation.symbol }
    var detail: String? { presentation.detail }
    var tint: Color { presentation.tint }

    private var presentation: Presentation {
        switch self {
        case .home:
            return Presentation("Başlangıç", "square.grid.2x2.fill", tint: .gray)
        case .tasks:
            return Presentation("Görev Yöneticisi", "gauge.with.dots.needle.67percent",
                                "Çalışan uygulamalar, kaynak kullanımı ve sisteme etki eden öğeler.", tint: .blue)
        case .translation:
            return Presentation("Ekran Çeviri", "character.bubble.fill",
                                "Ekrandan bölge seç, çeviriyi aynı yerde gör.", tint: .indigo)
        case .video:
            return Presentation("Video Kırpıcı", "film.stack.fill",
                                "Videoları ekle, önizle, kırp ve dışa aktar.", tint: .pink)
        case .replies:
            return Presentation("Hazır Yanıtlar", "text.bubble.fill",
                                "Kısayolu yaz, yanıt kendiliğinden yerine gelsin.", tint: .green)
        case .repeater:
            return Presentation("OtoTıklayıcı", "cursorarrow.click.2",
                                "Tetik tuşunu ve tekrarlanacak girişi seç.", tint: .orange)
        case .access:
            return Presentation("Engelsiz Erişim", "network.badge.shield.half.filled",
                                "Seçtiğin uygulamaları engel aşan bağlantı ve şifreli DNS ile aç.", tint: .teal)
        case .payda:
            return Presentation("Payda", "person.crop.rectangle.stack.fill",
                                "Sohbetteki müşterinin Payda kartı ve sohbetten dolan satış formu.", tint: .purple)
        case .permissions:
            return Presentation("İzinler", "lock.shield.fill", "Gözcü’nün çalışması için gereken macOS izinleri.", tint: .gray)
        }
    }

    private struct Presentation {
        let title: String
        let symbol: String
        let detail: String?
        let tint: Color

        init(_ title: String, _ symbol: String, _ detail: String? = nil, tint: Color) {
            self.title = title
            self.symbol = symbol
            self.detail = detail
            self.tint = tint
        }
    }
}
