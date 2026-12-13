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

    public struct VirtualCameraProfile: Decodable {
        public struct Step: Decodable {
            public let title, mac, windows: String
        }
        public let summary, details, player: String
        public let download, macInstaller, windowsInstaller: URL
        public let steps: [Step]
        public let inputArguments, outputArguments: [String]

        public func arguments(input: URL, output: URL) -> [String] {
            inputArguments + ["-i", input.path] + outputArguments + [output.path]
        }
    }

    public let virtualCamera: VirtualCameraProfile
    public let layout: Layout
    public let tools: [Tool]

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
