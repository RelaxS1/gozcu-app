import AppKit
import QuickLookThumbnailing
import SwiftUI

/// Dosyanın küçük resmi (Quick Look); gelene kadar sistem simgesi. Bellekte önbelleklenir.
struct KucukResim: View {
    let oge: KlasorOgesi
    let boyut: CGFloat
    @State private var resim: NSImage?

    @MainActor private static let onbellek: NSCache<NSString, NSImage> = {
        let onbellek = NSCache<NSString, NSImage>()
        onbellek.countLimit = 600
        return onbellek
    }()

    private var anahtar: NSString { "\(oge.url.path)|\(oge.degisme.timeIntervalSince1970)|\(Int(boyut))" as NSString }

    var body: some View {
        Group {
            if let resim {
                Image(nsImage: resim).resizable().aspectRatio(contentMode: oge.tur == .diger ? .fit : .fill)
            } else {
                Image(nsImage: NSWorkspace.shared.icon(forFile: oge.url.path)).resizable().aspectRatio(contentMode: .fit).padding(10)
            }
        }
        .frame(width: boyut, height: boyut)
        .clipped()
        .task(id: anahtar) { await yukle() }
    }

    @MainActor private func yukle() async {
        if oge.klasorMu { resim = nil; return }
        if let hazir = Self.onbellek.object(forKey: anahtar) { resim = hazir; return }
        let olcek = NSScreen.main?.backingScaleFactor ?? 2
        let istek = QLThumbnailGenerator.Request(fileAt: oge.url, size: CGSize(width: boyut, height: boyut), scale: olcek,
                                                 representationTypes: .thumbnail)
        guard let temsil = try? await QLThumbnailGenerator.shared.generateBestRepresentation(for: istek) else { return }
        let goruntu = temsil.nsImage
        Self.onbellek.setObject(goruntu, forKey: anahtar)
        resim = goruntu
    }
}
