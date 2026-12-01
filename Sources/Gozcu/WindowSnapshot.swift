import AppKit
import ImageIO

@MainActor
enum WindowSnapshot {
    static func write(window: NSWindow, name: String, statusFrame: NSRect?, to path: String) {
        guard let view = window.contentView else { return }
        let size = view.bounds.size
        guard let rep = NSBitmapImageRep(
            bitmapDataPlanes: nil, pixelsWide: Int(size.width) * 2, pixelsHigh: Int(size.height) * 2,
            bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
            colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return }
        rep.size = size
        view.cacheDisplay(in: view.bounds, to: rep)
        // Saydam zemini okunur bir düz renge oturt.
        guard let cg = rep.cgImage, let ctx = CGContext(
            data: nil, width: cg.width, height: cg.height, bitsPerComponent: 8, bytesPerRow: 0,
            space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return }
        let dark = window.effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        ctx.setFillColor(gray: dark ? 0.16 : 0.93, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 0, width: cg.width, height: cg.height))
        ctx.draw(cg, in: CGRect(x: 0, y: 0, width: cg.width, height: cg.height))
        guard let out = ctx.makeImage(), let dest = CGImageDestinationCreateWithURL(
            URL(fileURLWithPath: path) as CFURL, "public.png" as CFString, 1, nil) else { return }
        CGImageDestinationAddImage(dest, out, nil)
        let ok = CGImageDestinationFinalize(dest)
        let f = window.frame
        let info = "\(name) görünür=\(window.isVisible) çerçeve=\(Int(f.origin.x)),\(Int(f.origin.y)) \(Int(f.width))x\(Int(f.height)) "
            + "ekran=\(window.screen?.visibleFrame.debugDescription ?? "-") simge=\(statusFrame?.debugDescription ?? "-") yazıldı=\(ok)\n"
        try? info.write(toFile: path + ".txt", atomically: true, encoding: .utf8)
    }
}
