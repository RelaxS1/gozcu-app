import AppKit
import GozcuCore
import SwiftUI

/// `Gozcu --masa-onizleme <klasör>`: klasör paneli, şerit ve ayar sayfasının örnek verili ekran görüntüleri.
/// Pencereler diğer pencerelerin ARKASINDA açılır (ekranda görünmez); yalnız kendi pencereleri yakalanır.
@MainActor
enum MasaOnizleme {
    static func calistir(_ hedef: String) -> Int32 {
        let cikti = URL(fileURLWithPath: hedef, isDirectory: true)
        try? FileManager.default.createDirectory(at: cikti, withIntermediateDirectories: true)
        let ornek = FileManager.default.temporaryDirectory.appendingPathComponent("masa-onizleme-\(getpid())", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: ornek) }
        let sena = ornek.appendingPathComponent("Sena", isDirectory: true)
        for alt in ["Set 1 · plaj", "Set 2 · stüdyo", "Videolar"] {
            try? FileManager.default.createDirectory(at: sena.appendingPathComponent(alt), withIntermediateDirectories: true)
        }
        let renkler: [(NSColor, NSColor)] = [(.systemPink, .systemOrange), (.systemTeal, .systemBlue), (.systemPurple, .systemIndigo),
                                             (.systemYellow, .systemRed), (.systemGreen, .systemTeal), (.systemOrange, .systemBrown)]
        for (sira, renk) in renkler.enumerated() {
            resim(renk.0, renk.1, metin: "\(sira + 1)").write(to: sena.appendingPathComponent(String(format: "foto-%02d.png", sira + 1)))
        }

        let masa = FerdiumMasasi(kalici: false)
        var ayar = MasaAyarlari()
        ayar.acik = true
        ayar.klasorler = ["Sena": sena.path, "Elena": "/Users/ornek/Ferdium/Elena", "Hevin": "/Users/ornek/Ferdium/Hevin"]
        masa.ayarlar = ayar
        masa.onizlemeKur(hesap: "Sena", hesaplar: [FerdiumHesap(ad: "Elena", okunmamis: 2), FerdiumHesap(ad: "Sarah"),
                                                  FerdiumHesap(ad: "Zara", okunmamis: 1), FerdiumHesap(ad: "Sena", nokta: true),
                                                  FerdiumHesap(ad: "Hevin"), FerdiumHesap(ad: "Telegram")],
                         sonBildirim: "Elena")
        masa.gezgin.hesabaGec("Sena", kok: sena)
        masa.gezgin.ac(sena.appendingPathComponent("Set 1 · plaj"))
        for (sira, renk) in renkler.prefix(3).enumerated() {
            resim(renk.1, renk.0, metin: "P\(sira + 1)").write(to: sena.appendingPathComponent("Set 1 · plaj/plaj-\(sira + 1).png"))
        }
        masa.gezgin.yenile()

        var basarili = true
        // 1) Klasör paneli
        let panel = pencere(KlasorPaneliView(masa: masa, gezgin: masa.gezgin), boyut: NSSize(width: 957, height: 400))
        bekle(2.5)
        basarili = yakala(panel, cikti.appendingPathComponent("1-klasor-paneli.png")) && basarili
        panel.orderOut(nil)
        masa.gezgin.geri()
        // 2) Önizleme açıkken
        masa.gezgin.onizleme = masa.gezgin.ogeler.first { !$0.klasorMu }?.url
        let panel2 = pencere(KlasorPaneliView(masa: masa, gezgin: masa.gezgin), boyut: NSSize(width: 957, height: 400))
        bekle(1.0)
        basarili = yakala(panel2, cikti.appendingPathComponent("2-onizleme.png")) && basarili
        panel2.orderOut(nil)
        masa.gezgin.onizleme = nil
        // 3) Şerit
        let bicim = SeritBicimi()
        bicim.bagli = false
        let serit = pencere(MasaSeridiView(masa: masa, bicim: bicim, surukle: { _ in }).padding(8), boyut: nil)
        bekle(0.6)
        basarili = yakala(serit, cikti.appendingPathComponent("3-serit.png")) && basarili
        serit.orderOut(nil)
        // 4) Ayar sayfası
        let sayfa = pencere(FerdiumMasasiPage(masa: masa).background(ToolboxStyle.canvas), boyut: NSSize(width: 880, height: 1060))
        bekle(1.0)
        basarili = yakala(sayfa, cikti.appendingPathComponent("4-ayar-sayfasi.png")) && basarili
        sayfa.orderOut(nil)
        print(basarili ? "önizlemeler yazıldı: \(cikti.path)" : "önizleme yakalanamadı")
        return basarili ? 0 : 1
    }

    private static func bekle(_ saniye: Double) { RunLoop.main.run(until: Date().addingTimeInterval(saniye)) }

    private static func pencere<V: View>(_ gorunum: V, boyut: NSSize?) -> NSWindow {
        let host = NSHostingView(rootView: gorunum.preferredColorScheme(.dark))
        host.appearance = NSAppearance(named: .darkAqua)
        let olcu = boyut ?? host.fittingSize
        let pencere = NSWindow(contentRect: NSRect(origin: .zero, size: olcu), styleMask: [.borderless], backing: .buffered, defer: false)
        pencere.contentView = host
        pencere.isOpaque = boyut != nil
        pencere.backgroundColor = boyut == nil ? .clear : NSColor(ToolboxStyle.canvas)
        pencere.appearance = NSAppearance(named: .darkAqua)
        if let ekran = NSScreen.screens.first { pencere.setFrameOrigin(NSPoint(x: ekran.frame.midX - olcu.width / 2, y: ekran.frame.midY - olcu.height / 2)) }
        pencere.orderBack(nil)
        return pencere
    }

    private static func yakala(_ pencere: NSWindow, _ dosya: URL) -> Bool {
        let surec = Process()
        surec.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        surec.arguments = ["-x", "-o", "-l\(pencere.windowNumber)", dosya.path]
        guard (try? surec.run()) != nil else { return false }
        surec.waitUntilExit()
        return surec.terminationStatus == 0 && FileManager.default.fileExists(atPath: dosya.path)
    }

    private static func resim(_ a: NSColor, _ b: NSColor, metin: String) -> Data {
        let boyut = NSSize(width: 480, height: 600)
        let goruntu = NSImage(size: boyut, flipped: false) { alan in
            NSGradient(starting: a, ending: b)?.draw(in: alan, angle: 60)
            let yazi = NSAttributedString(string: metin, attributes: [.font: NSFont.systemFont(ofSize: 160, weight: .heavy),
                                                                       .foregroundColor: NSColor.white.withAlphaComponent(0.85)])
            yazi.draw(at: NSPoint(x: alan.midX - yazi.size().width / 2, y: alan.midY - yazi.size().height / 2))
            return true
        }
        guard let tiff = goruntu.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
              let png = rep.representation(using: .png, properties: [:]) else { return Data() }
        return png
    }
}

private extension Data {
    func write(to url: URL) { try? self.write(to: url, options: .atomic) }
}
