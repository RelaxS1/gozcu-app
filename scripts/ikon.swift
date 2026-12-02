// Uygulama simgesini üretir: swift scripts/ikon.swift <çıktı.png>
// Headless bağlamda NSImage.lockFocus güvenilmez → CGContext + CGImageDestination.
import AppKit
import ImageIO
import UniformTypeIdentifiers

let out = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "AppIcon.png"
let size = 1024
guard let ctx = CGContext(
    data: nil, width: size, height: size, bitsPerComponent: 8, bytesPerRow: 0,
    space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
else { fatalError("bağlam açılamadı") }

// macOS simge ızgarası: 824pt gövde, 100pt pay, ~185pt köşe.
let body = CGRect(x: 100, y: 100, width: 824, height: 824)
let shape = CGPath(roundedRect: body, cornerWidth: 185, cornerHeight: 185, transform: nil)
ctx.saveGState()
ctx.setShadow(offset: CGSize(width: 0, height: -12), blur: 28, color: CGColor(gray: 0, alpha: 0.35))
ctx.addPath(shape)
ctx.setFillColor(CGColor(red: 0.09, green: 0.11, blue: 0.2, alpha: 1))
ctx.fillPath()
ctx.restoreGState()

ctx.saveGState()
ctx.addPath(shape)
ctx.clip()
let colors = [
    CGColor(red: 0.16, green: 0.22, blue: 0.42, alpha: 1),
    CGColor(red: 0.06, green: 0.08, blue: 0.16, alpha: 1),
] as CFArray
if let g = CGGradient(colorsSpace: CGColorSpaceCreateDeviceRGB(), colors: colors, locations: [0, 1]) {
    ctx.drawLinearGradient(g, start: CGPoint(x: 512, y: 924), end: CGPoint(x: 512, y: 100), options: [])
}
// Üstte ince ışık çizgisi
ctx.setStrokeColor(CGColor(gray: 1, alpha: 0.16))
ctx.setLineWidth(6)
ctx.addPath(CGPath(roundedRect: body.insetBy(dx: 3, dy: 3), cornerWidth: 182, cornerHeight: 182, transform: nil))
ctx.strokePath()
ctx.restoreGState()

let config = NSImage.SymbolConfiguration(pointSize: 400, weight: .semibold)
    .applying(NSImage.SymbolConfiguration(paletteColors: [.white]))
if let symbol = NSImage(systemSymbolName: "binoculars.fill", accessibilityDescription: nil)?
    .withSymbolConfiguration(config) {
    let s = symbol.size
    let scale = min(520 / s.width, 520 / s.height)
    let rect = CGRect(x: 512 - s.width * scale / 2, y: 512 - s.height * scale / 2,
                      width: s.width * scale, height: s.height * scale)
    let ns = NSGraphicsContext(cgContext: ctx, flipped: false)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = ns
    symbol.draw(in: rect)
    NSGraphicsContext.restoreGraphicsState()
}

guard let img = ctx.makeImage(),
      let dest = CGImageDestinationCreateWithURL(
        URL(fileURLWithPath: out) as CFURL, UTType.png.identifier as CFString, 1, nil)
else { fatalError("görüntü üretilemedi") }
CGImageDestinationAddImage(dest, img, nil)
guard CGImageDestinationFinalize(dest) else { fatalError("yazılamadı") }
print("simge: \(out)")
