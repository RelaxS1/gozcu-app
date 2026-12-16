import GozcuCore
import SwiftUI

enum HubSection: String, CaseIterable, Identifiable {
    case home, awake, tasks, translation, video, replies, repeater, access, payda, sentence, general, permissions, splitCam

    var id: Self { self }

    private static let presentation = Dictionary(uniqueKeysWithValues: (ToolboxCatalog.shared.tools + [ToolboxCatalog.macSplitCam]).map { ($0.id, $0) })

    static let navigation: [Self] = ToolboxCatalog.shared.tools.map { tool in
        guard let section = Self(rawValue: tool.id) else { preconditionFailure("Bilinmeyen Gözcü aracı: \(tool.id)") }
        return section
    } + [.splitCam]
    static let tools: [Self] = navigation.filter { $0 != .home && $0 != .general && $0 != .permissions }

    /// Eski komut satırı ve tercih değeri.
    static func resolve(_ raw: String) -> Self? { raw == "roblox" ? .access : Self(rawValue: raw) }

    var tool: ToolboxCatalog.Tool { Self.presentation[rawValue]! }
    var title: String { tool.title }
    var detail: String? { tool.detail }
    var tint: Color { ToolboxStyle.color(tool.tint) }
}
