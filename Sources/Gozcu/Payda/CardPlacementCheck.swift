import AppKit
import GozcuCore

/// `Gozcu --kart-yeri-sinama`: GERÇEK müşteri kartı paneliyle (saydam, ekranda görünmez; ağ yok) yerleşimi sınar:
/// köşeye bağlı durur, büyüyünce bağlı köşe yerinde kalır, küçülünce geri döner, köşeye yakın bırakılınca oturur,
/// × yalnız o sohbet için gizler, "Sağ üst köşeye al" varsayılana döndürür.
@MainActor
enum CardPlacementCheck {
    static func run() -> Int32 {
        var failed = 0
        func check(_ ok: Bool, _ name: String, _ detail: @autoclosure () -> String = "") {
            print("\(ok ? "✓" : "✗") \(name)\(ok ? "" : " — \(detail())")")
            if !ok { failed += 1 }
        }
        func wait(_ seconds: Double = 0.5) { RunLoop.main.run(until: Date().addingTimeInterval(seconds)) }
        func near(_ a: CGFloat, _ b: CGFloat) -> Bool { abs(a - b) <= 1 }

        let config = PaydaProjectConfig(id: "sinama", name: "Gözcü Demo", accounts: ["Mia"], banks: ["Akbank"],
                                        saleCategories: ["Video"], tones: ["Samimi"], priceListTitles: [])
        let chatA = ChatIdentity(bundleID: "org.ferdium.ferdium-app", appName: "Ferdium", windowTitle: "Ferdium - Mia - WhatsApp",
                                 phone: "+41790000001", chatName: nil)
        let chatB = ChatIdentity(bundleID: "org.ferdium.ferdium-app", appName: "Ferdium", windowTitle: "Ferdium - Mia - WhatsApp",
                                 phone: "+41790000002", chatName: nil)
        let bridge = PaydaBridge(preview: true)
        bridge.loadPreview(config: config, chat: chatA, typed: "", reply: ("", ""))
        bridge.customerPreview()
        bridge.markPreviewSignedIn()
        bridge.settings.cardPlacement = CardPlacement(corner: .bottomRight, dx: 12, dy: 12, screen: nil)
        let replies = ReadyReplies(url: FileManager.default.temporaryDirectory.appendingPathComponent("kart-yeri-\(UUID().uuidString).json"),
                                   legacyURL: FileManager.default.temporaryDirectory.appendingPathComponent("yok.json"))
        let panels = PaydaPanels(bridge: bridge, replies: replies)
        panels.testInvisible = true
        panels.updateCard()
        wait()
        guard let screen = NSScreen.screens.first, let start = panels.testCardFrame else {
            print("✗ kart açılmadı"); return 1
        }
        let area = screen.visibleFrame
        print("ekran \(Int(area.width))×\(Int(area.height)) · kart \(Int(start.width))×\(Int(start.height))")
        check(near(start.maxX, area.maxX - 12) && near(start.minY, area.minY + 12), "kart sağ alt köşede (12 pay)", "\(start)")

        panels.testResize(height: start.height + 200)
        let grown = panels.testCardFrame ?? .zero
        check(near(grown.minY, start.minY) && near(grown.height, start.height + 200), "alt köşede büyüyünce alt kenar yerinde, yukarı uzar", "\(grown)")
        panels.testResize(height: start.height)
        let back = panels.testCardFrame ?? .zero
        check(back == start, "küçülünce eski yerine döner", "\(back)")

        panels.testDrop(origin: NSPoint(x: area.minX + 20, y: area.maxY - start.height - 25))
        wait(0.4)
        let snapped = panels.testCardFrame ?? .zero
        let placement = bridge.settings.cardPlacement
        check(placement?.corner == .topLeft && placement?.dx == 12 && placement?.dy == 12 && placement?.screen == PaydaPanels.key(for: screen),
              "köşeye yakın bırakılınca sol üst köşeye oturur ve kaydedilir", "\(String(describing: placement))")
        check(near(snapped.minX, area.minX + 12) && near(snapped.maxY, area.maxY - 12), "kart sol üst köşede", "\(snapped)")
        panels.testResize(height: start.height + 150)
        let down = panels.testCardFrame ?? .zero
        check(near(down.maxY, snapped.maxY), "üst köşede büyüyünce üst kenar yerinde, aşağı uzar", "\(down)")
        panels.testResize(height: start.height)

        panels.testDrop(origin: NSPoint(x: area.minX + 300, y: area.maxY - start.height - 150))
        wait(0.4)
        let free = panels.testCardFrame ?? .zero
        check(near(free.minX, area.minX + 300) && near(free.maxY, area.maxY - 150), "ortaya bırakılan kart orada kalır", "\(free)")

        panels.hideCard()
        check(panels.testCardFrame == nil, "× kartı gizler")
        panels.updateCard()
        check(panels.testCardFrame == nil, "aynı sohbette gizli kalır")
        bridge.loadPreview(config: config, chat: chatB, typed: "", reply: ("", ""))
        panels.updateCard()
        check(panels.testCardFrame != nil, "başka sohbet açılınca kart yine görünür")
        bridge.loadPreview(config: config, chat: chatA, typed: "", reply: ("", ""))
        panels.updateCard()
        check(panels.testCardFrame != nil, "gizlenen sohbete dönünce de görünür (gizleme bir kerelik)")

        bridge.settings.cardPlacement = nil
        wait(0.4)
        let reset = panels.testCardFrame ?? .zero
        check(near(reset.maxX, area.maxX - 12) && near(reset.maxY, area.maxY - 12), "“Sağ üst köşeye al” varsayılana döndürür", "\(reset)")

        print(failed == 0 ? "GEÇTİ" : "KALDI: \(failed)")
        return failed == 0 ? 0 : 1
    }
}
