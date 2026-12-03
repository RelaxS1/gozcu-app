import Foundation

public struct ToolboxCatalog: Decodable {
    public struct Layout: Decodable {
        public let windowWidth, windowHeight, minimumWidth, minimumHeight, sidebarWidth: Double
        public let pagePadding, cardSize, cardWidth, gap, radius: Double
        public let background, sidebar, card, border, selection, text, secondary: String
        public let subheading, subtitle: String
    }

    public struct Tool: Decodable {
        public let id, title, tint: String
        public let detail: String?
        public let lines: [[Double]]
    }

    public let layout: Layout
    public let tools: [Tool]

    public static let shared: ToolboxCatalog = {
        guard let url = Bundle.module.url(forResource: "Toolbox", withExtension: "json") else {
            preconditionFailure("Toolbox.json Gözcü paketinde bulunamadı.")
        }
        do {
            return try JSONDecoder().decode(ToolboxCatalog.self, from: Data(contentsOf: url))
        } catch {
            preconditionFailure("Toolbox.json okunamadı: \(error)")
        }
    }()
}
