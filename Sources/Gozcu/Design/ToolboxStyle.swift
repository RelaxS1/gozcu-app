import GozcuCore
import SwiftUI

enum ToolboxStyle {
    static let layout = ToolboxCatalog.shared.layout
    static let canvas = color(layout.background)
    static let sidebar = color(layout.sidebar)
    static let card = color(layout.card)
    static let border = color(layout.border)
    static let selection = color(layout.selection)
    static let text = color(layout.text)
    static let secondary = color(layout.secondary)

    static func color(_ hex: String) -> Color {
        let value = UInt32(hex.dropFirst(), radix: 16) ?? 0
        return Color(red: Double(value >> 16) / 255, green: Double((value >> 8) & 255) / 255,
                     blue: Double(value & 255) / 255)
    }
}

/// Araç kartı, kenar çubuğu ve sayfa başlığı aynı ölçeklenebilir çizimi kullanır.
struct ToolboxIcon: View {
    let section: HubSection
    let size: CGFloat

    var body: some View {
        Canvas { context, drawingSize in
            let scale = drawingSize.width / 40
            let offset = 8 * scale
            var path = Path()
            for line in section.tool.lines where line.count >= 4 {
                path.move(to: CGPoint(x: offset + line[0] * scale, y: offset + line[1] * scale))
                for index in stride(from: 2, to: line.count - 1, by: 2) {
                    path.addLine(to: CGPoint(x: offset + line[index] * scale, y: offset + line[index + 1] * scale))
                }
            }
            context.stroke(path, with: .color(.white), style: StrokeStyle(lineWidth: 1.5 * scale, lineCap: .round, lineJoin: .round))
        }
        .frame(width: size, height: size)
        .background(ToolboxStyle.color(section.tool.tint), in: RoundedRectangle(cornerRadius: size * 0.24))
        .accessibilityHidden(true)
    }
}
