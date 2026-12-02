import AppKit
import GozcuCore
import ImageIO
import SwiftUI
import UniformTypeIdentifiers

/// `Gozcu --anlik-goruntu <klasör>`: paneli GERÇEK verilerle, pencere açmadan PNG'ye çizer.
/// Ekran kaydı izni istemez, ekranda hiçbir şey göstermez; tasarım doğrulaması içindir.
/// Arkadaki bulanıklık pencere sunucusu gerektirdiği için burada düz bir zeminle taklit edilir.
enum Snapshot {
    struct Frame: View {
        @ObservedObject var store: Store
        let dark: Bool

        var body: some View {
            ZStack {
                LinearGradient(
                    colors: dark
                        ? [Color(red: 0.10, green: 0.13, blue: 0.24), Color(red: 0.30, green: 0.16, blue: 0.33)]
                        : [Color(red: 0.62, green: 0.76, blue: 0.93), Color(red: 0.93, green: 0.80, blue: 0.78)],
                    startPoint: .topLeading, endPoint: .bottomTrailing)
                PanelChrome(store: store)
                    .frame(width: Layout.width, height: Layout.height)
                    .background(
                        (dark ? Color(white: 0.13).opacity(0.90) : Color(white: 0.97).opacity(0.88)),
                        in: RoundedRectangle(cornerRadius: Layout.corner, style: .continuous))
                    .clipShape(RoundedRectangle(cornerRadius: Layout.corner, style: .continuous))
                    .shadow(color: .black.opacity(0.35), radius: 30, y: 14)
            }
            .frame(width: Layout.width + 80, height: Layout.height + 80)
        }
    }

    static func run(directory: String) -> Never {
        let app = NSApplication.shared
        app.setActivationPolicy(.prohibited)
        let fm = FileManager.default
        try? fm.createDirectory(atPath: directory, withIntermediateDirectories: true)
        // Gerçek kullanıcı durumuna dokunma: onay/temel çizgi geçici klasörde.
        let tmp = fm.temporaryDirectory.appendingPathComponent("gozcu-anlik-\(getpid())")
        let store = Store(stateStore: StateStore(directory: tmp))
        store.loadSynchronously()

        var ok = true
        func shot(_ name: String, dark: Bool, _ setup: () -> Void) {
            setup()
            let path = directory + "/" + name + ".png"
            let done = render(store: store, dark: dark, to: path)
            print(done ? "yazıldı: \(path)" : "YAZILAMADI: \(path)")
            ok = ok && done
        }

        shot("1-uygulamalar-koyu", dark: true) { store.tab = .apps }
        shot("2-uygulamalar-acik", dark: false) { store.tab = .apps }
        shot("3-arka-plan-koyu", dark: true) { store.tab = .background; store.sort = .cpu }
        shot("4-arka-plan-sistem-acik", dark: false) {
            store.tab = .background; store.sort = .gpu; store.showSystemProcs = true
        }
        shot("5-sistem-koyu", dark: true) { store.tab = .system; store.sort = .memory }
        shot("6-sistem-acik", dark: false) { store.tab = .system }
        // Durum örnekleri (tasarım doğrulaması): YENİ rozeti + bildirim + onay kartı.
        shot("7-durumlar-koyu", dark: true) {
            store.tab = .system
            if let i = store.systemItems.firstIndex(where: { $0.section == .startup }) {
                store.systemItems[i].isNew = true
            }
            store.show("com.ornek.servis durduruldu ve engellendi.")
        }
        shot("8-onay-acik", dark: false) {
            store.tab = .apps
            store.toast = nil
            store.confirm = Confirm(title: "“Örnek Uygulama” zorla kapatılsın mı?",
                                    message: "Kaydedilmemiş değişiklikler kaybolur.",
                                    action: "Zorla Kapat", destructive: true) {}
        }
        try? fm.removeItem(at: tmp)
        exit(ok ? 0 : 1)
    }

    static func render(store: Store, dark: Bool, to path: String) -> Bool {
        let size = NSSize(width: Layout.width + 80, height: Layout.height + 80)
        let host = NSHostingView(rootView: Frame(store: store, dark: dark))
        host.frame = NSRect(origin: .zero, size: size)
        let window = NSWindow(contentRect: host.frame, styleMask: [.borderless],
                              backing: .buffered, defer: false)
        window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        window.contentView = host
        host.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.5))
        host.layoutSubtreeIfNeeded()

        let scale = 2
        guard let rep = NSBitmapImageRep(
            bitmapDataPlanes: nil, pixelsWide: Int(size.width) * scale, pixelsHigh: Int(size.height) * scale,
            bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
            colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return false }
        rep.size = size
        host.cacheDisplay(in: host.bounds, to: rep)
        guard let cg = rep.cgImage,
              let dest = CGImageDestinationCreateWithURL(
                URL(fileURLWithPath: path) as CFURL, UTType.png.identifier as CFString, 1, nil)
        else { return false }
        CGImageDestinationAddImage(dest, cg, nil)
        return CGImageDestinationFinalize(dest)
    }
}
