import AppKit
import GozcuCore

@MainActor
extension AppDelegate {
    @objc private func toggleLauncher() { productivity.activateFromShortcut() }
    @objc private func showToolPage(_ item: NSMenuItem) {
        guard let raw = item.representedObject as? String,
              let section = HubSection(rawValue: raw) else { return }
        hub.show(section)
    }
    @objc private func newReply() { hub.newReply() }

    func validateMenuItem(_ item: NSMenuItem) -> Bool {
        return true
    }

    func installMainMenu() {
        let menu = NSMenu()
        let appItem = NSMenuItem()
        let appMenu = NSMenu(title: "Gözcü")
        appItem.submenu = appMenu
        menu.addItem(appItem)
        let search = appMenu.addItem(withTitle: "Gözcü Araması", action: #selector(toggleLauncher), keyEquivalent: " ")
        search.target = self
        addToolItems(to: appMenu, homeShortcut: "0")
        appMenu.addItem(.separator())
        let servicesItem = appMenu.addItem(withTitle: "Servisler", action: nil, keyEquivalent: "")
        let services = NSMenu(title: "Servisler")
        servicesItem.submenu = services
        NSApp.servicesMenu = services
        appMenu.addItem(.separator())
        appMenu.addItem(withTitle: "Gözcü’yü Gizle", action: #selector(NSApplication.hide(_:)), keyEquivalent: "h").target = NSApp
        appMenu.addItem(withTitle: "Gözcü’den Çık", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q").target = NSApp
        let fileItem = NSMenuItem()
        let file = NSMenu(title: "Dosya")
        fileItem.submenu = file
        menu.addItem(fileItem)
        file.addItem(withTitle: "Yeni Yanıt", action: #selector(newReply), keyEquivalent: "n").target = self
        file.addItem(withTitle: "Pencereyi Kapat", action: #selector(NSWindow.performClose(_:)), keyEquivalent: "w")
        let editItem = NSMenuItem()
        let edit = NSMenu(title: "Düzen")
        editItem.submenu = edit
        menu.addItem(editItem)
        for (title, action, key) in [("Geri Al", "undo:", "z"), ("Kes", "cut:", "x"),
                                     ("Kopyala", "copy:", "c"), ("Yapıştır", "paste:", "v"),
                                     ("Tümünü Seç", "selectAll:", "a")] {
            edit.addItem(withTitle: title, action: NSSelectorFromString(action), keyEquivalent: key)
        }
        NSApp.mainMenu = menu
    }

    func addToolItems(to menu: NSMenu, homeShortcut: String = "") {
        for section in HubSection.navigation {
            let title = section == .home ? "Tüm Araçlar" : section.title
            let item = menu.addItem(withTitle: title, action: #selector(showToolPage(_:)),
                                    keyEquivalent: section == .home ? homeShortcut : "")
            item.target = self
            item.representedObject = section.rawValue
        }
        menu.addItem(.separator())
        let awake = menu.addItem(withTitle: "Sürekli açık (Mac uyumasın)", action: #selector(toggleKeepAwake),
                                 keyEquivalent: "")
        awake.target = self
        awake.state = KeepAwake.shared.isOn ? .on : .off
        awake.toolTip = "Ekran kararabilir, ekran koruyucu açılabilir; Mac uyumaz, arka plandaki işler sürer."
        menu.addItem(.separator())
        if let update = Updater.shared.available {
            let item = menu.addItem(withTitle: Updater.shared.busy ? "Güncelleniyor…" : "Gözcü \(update.version) sürümüne güncelle",
                                    action: #selector(installUpdate), keyEquivalent: "")
            item.target = self
            item.image = NSImage(systemSymbolName: "arrow.down.circle.fill", accessibilityDescription: nil)
        }
        menu.addItem(withTitle: "Güncellemeleri denetle (\(Updater.currentVersion))", action: #selector(checkUpdates),
                     keyEquivalent: "").target = self
    }

    @objc func installUpdate() {
        Task {
            if let problem = await Updater.shared.install() { Self.alert("Güncellenemedi", problem) }
        }
    }

    @objc func checkUpdates() {
        Task {
            let result = await Updater.shared.check(manual: true)
            if Updater.shared.available == nil { Self.alert("Güncelleme", result) }
        }
    }

    static func alert(_ title: String, _ text: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        NSApp.activate(ignoringOtherApps: true)
        alert.runModal()
    }
}
