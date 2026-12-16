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

    public static let macSplitCam = Tool(id: "splitCam", title: "Sanal Kamera",
        tint: "#7358D8", detail: "SplitCam için video hazırla",
        lines: [[3, 6, 15, 6, 15, 18, 3, 18, 3, 6], [15, 10, 21, 6, 21, 18, 15, 14]])

    public static let shared: ToolboxCatalog = {
        // SwiftPM'in varsayılan yolu geliştirme ikilisi içindir. Dağıtılan .app
        // paketi SwiftPM kaynaklarını Contents/Resources altında taşır.
        let bundle = Bundle.main.url(forResource: "Gozcu_GozcuCore", withExtension: "bundle")
            .flatMap(Bundle.init(url:)) ?? Bundle.module
        guard let url = bundle.url(forResource: "Toolbox", withExtension: "json") else {
            preconditionFailure("Toolbox.json Gözcü paketinde bulunamadı.")
        }
        do {
            return try JSONDecoder().decode(ToolboxCatalog.self, from: Data(contentsOf: url))
        } catch {
            preconditionFailure("Toolbox.json okunamadı: \(error)")
        }
    }()
}
