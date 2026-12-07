import AppKit
import GozcuCore
import SwiftUI

/// `Gozcu --payda-form-onizleme <klasör>`: formu ağa çıkmadan test verisiyle ekran dışında çizer (PNG).
@MainActor
enum PaydaFormPreview {
    static func run(directory: String) {
        let config = PaydaProjectConfig(id: "onizleme", name: "Gözcü Demo", accounts: ["Lara", "Mia"], banks: ["Ziraat", "Akbank"],
                                        saleCategories: ["Sexchat", "Kamera", "Fotoğraf", "Video", "Buluşma", "Dominachat", "Bahşiş"], tones: ["Samimi", "Resmi", "Arkadaşça"],
                                        priceListTitles: ["Fiyat listesi 2026"])
        let chat = ChatIdentity(bundleID: "org.ferdium.ferdium-app", appName: "Ferdium", windowTitle: "Ferdium - Mia - WhatsApp",
                                phone: "+41791234567", chatName: nil)
        for (name, amount, dark) in [("gorusme", "", true), ("satis", "70", true), ("gorusme-acik", "", false)] {
            let bridge = PaydaBridge(preview: true)
            bridge.loadPreview(config: config, chat: chat, typed: "ok 70.- auf akbank bitte",
                               reply: ("Fiyat listesi 2026", "Sexchat 30min 55.-\nDominachat 30min 60.-\n12 videos und 25 bilder 70.-\nDickrating 25.-"))
            let view = PaydaFormView(bridge: bridge, close: {}, initialAmount: amount)
                .environment(\.colorScheme, dark ? .dark : .light)
                .background(Color(nsColor: .windowBackgroundColor))
            let host = NSHostingView(rootView: view)
            host.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            host.frame = NSRect(origin: .zero, size: host.fittingSize)
            let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
            window.contentView = host
            host.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.3))
            guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { continue }
            host.cacheDisplay(in: host.bounds, to: rep)
            let url = URL(fileURLWithPath: directory).appendingPathComponent("payda-form-\(name).png")
            try? rep.representation(using: .png, properties: [:])?.write(to: url)
            print("yazıldı: \(url.path)")
        }
        renderExtras(directory: directory, config: config, chat: chat)
    }

    /// Kart ekleri: önerilen metin, hatırlatma, doldurulmadı sayısı; ses, hatırlatma ve aktarma pencereleri.
    private static func renderExtras(directory: String, config: PaydaProjectConfig, chat: ChatIdentity) {
        let bridge = PaydaBridge(preview: true)
        bridge.loadPreview(config: config, chat: chat, typed: "hallo schatz, zahlung bitte auf akbank", reply: ("", ""))
        bridge.loadPreviewExtras()
        let replies = ReadyReplies(url: FileManager.default.temporaryDirectory.appendingPathComponent("onizleme-yanitlar-\(UUID().uuidString).json"),
                                   legacyURL: FileManager.default.temporaryDirectory.appendingPathComponent("yok.json"))
        let rogue = PaydaBridge(preview: true)
        rogue.loadPreview(config: config, chat: chat, typed: "", reply: ("", ""))
        rogue.loadPreviewExtras()
        rogue.customerPreview(fraud: true)
        let views: [(String, AnyView)] = [
            ("kart", AnyView(CustomerCardView(bridge: bridge, openForm: { _ in })
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous)))),
            ("kart-dolandirici", AnyView(CustomerCardView(bridge: rogue, openForm: { _ in })
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous)))),
            ("kart-ses", AnyView(CustomerCardView(bridge: bridge, openForm: { _ in }, startWithVoice: true)
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous)))),
            ("kart-dolandirici-onay", AnyView(CustomerCardView(bridge: bridge, openForm: { _ in }, startWithFraudConfirm: true)
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous)))),
            ("engel", AnyView(PaydaBlockView(bridge: rogue, mode: .fraud, close: {}))),
            ("ses", AnyView(PaydaVoiceView(bridge: bridge, close: {}, initialText: "Hallo Schatz, ich bin in fünf Minuten wieder da 😘"))),
            ("hatirlatma", AnyView(PaydaReminderView(bridge: bridge, close: {}))),
            ("aktar", AnyView(PaydaSnippetImportView(bridge: bridge, replies: replies, scrolls: false, close: {}).padding(20).frame(width: 620))),
            // Yeni sürüm varken: kartın üstünde turuncu "Güncelle" (son çizilir; öncekiler düğmesiz kalsın).
            ("kart-guncelleme", AnyView(CustomerCardView(bridge: bridge, openForm: { _ in })
                .background(VisualEffectBackground(material: .hudWindow))
                .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous)))),
            ("kenar-guncelleme", AnyView(VStack(spacing: 6) { UpdateButton(); PermissionPrompts(permissions: GozcuPermissions()) }.padding(12).frame(width: 230))),
        ]
        for (name, content) in views {
            if name == "kart-guncelleme" { Updater.shared.showPreviewUpdate(version: "9.9.9") }
            let view = content.environment(\.colorScheme, .dark).background(Color(nsColor: .windowBackgroundColor))
            let host = NSHostingView(rootView: view)
            host.appearance = NSAppearance(named: .darkAqua)
            host.frame = NSRect(origin: .zero, size: host.fittingSize)
            let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
            window.contentView = host
            host.layoutSubtreeIfNeeded()
            RunLoop.main.run(until: Date().addingTimeInterval(0.5))
            host.frame = NSRect(origin: .zero, size: host.fittingSize)
            guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { continue }
            host.cacheDisplay(in: host.bounds, to: rep)
            let url = URL(fileURLWithPath: directory).appendingPathComponent("payda-\(name).png")
            try? rep.representation(using: .png, properties: [:])?.write(to: url)
            print("yazıldı: \(url.path)")
        }
    }
}

/// `Gozcu --liste-onizleme <png>`: sahte bir WhatsApp listesi üzerine işaret katmanını ekran dışında çizer.
@MainActor
enum PaydaListPreview {
    static func run(path: String) {
        let model = ListOverlayModel()
        let rows: [(String, String, PaydaListStatus, Bool)] = [
            ("+41 79 123 45 67", "14:02", .customer(purchases: 3), false),
            ("+41 76 555 44 33", "13:47", .timeWaster(accounts: 2), true),
            ("+49 151 2345 6789", "12:10", .new, true),
            ("+41 78 999 00 11", "dün", .blockSuggested(accounts: 4), false),
            ("+41 77 222 33 44", "Pzt", .blocked, false),
        ]
        model.badges = rows.enumerated().map { index, row in
            ListBadge(id: row.0, frame: CGRect(x: 0, y: 110 + CGFloat(index) * 76, width: 385, height: 76),
                      status: row.2, needsEntry: row.3)
        }
        let list = ZStack(alignment: .topLeading) {
            Color(white: 0.07)
            VStack(spacing: 0) {
                Text("Sohbetler").font(.title3.bold()).foregroundStyle(.white).frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.horizontal, 16).frame(height: 110, alignment: .center)
                ForEach(rows, id: \.0) { row in
                    HStack(alignment: .top, spacing: 12) {
                        Circle().fill(Color.gray.opacity(0.5)).frame(width: 49, height: 49)
                        VStack(alignment: .leading, spacing: 4) {
                            HStack {
                                Text(row.0).font(.system(size: 16)).foregroundStyle(.white)
                                Spacer()
                                Text(row.1).font(.system(size: 12)).foregroundStyle(.gray)
                            }
                            Text("Hallo, wie viel kostet es?").font(.system(size: 14)).foregroundStyle(.gray)
                        }
                    }
                    .padding(.horizontal, 14).padding(.top, 12).frame(height: 76, alignment: .top)
                }
            }
            ListBadgesView(model: model)
        }
        .frame(width: 385, height: 110 + 76 * 5)
        let host = NSHostingView(rootView: list)
        host.frame = NSRect(x: 0, y: 0, width: 385, height: 110 + 76 * 5)
        let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = host
        host.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.3))
        guard let rep = host.bitmapImageRepForCachingDisplay(in: host.bounds) else { return }
        host.cacheDisplay(in: host.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
        print("yazıldı: \(path)")
    }
}
