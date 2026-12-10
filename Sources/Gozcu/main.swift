import GozcuCore
import AppKit

let arguments = CommandLine.arguments
if let i = arguments.firstIndex(of: "--anlik-goruntu"), i + 1 < arguments.count {
    Snapshot.run(directory: arguments[i + 1])
}

if arguments.contains("--akis-sinamasi") {
    FlowTest.run()
}

if arguments.contains("--rapor-sinama") {
    RaporSinamasi.run()
}

if let i = arguments.firstIndex(of: "--rapor-dene"), i + 1 < arguments.count {
    // Verilen adrese tek bir `tani` raporu (sürüm sonu "-sinama") gönderir, komut kayıtlarını bir kez okur.
    let reporter = Raporlayici(adres: RaporKurallari.adres(ortam: ["GOZCU_RAPOR_ADRESI": arguments[i + 1]]))
    let (code, id) = reporter.denemeGonder()
    print("rapor: HTTP \(code.map(String.init) ?? "yok (ağ hatası)") · id \(id) · kurulum \(reporter.kurulum())")
    for line in reporter.denemeKomutlar() { print(line) }
    exit(code.map { (200..<300).contains($0) } == true ? 0 : 1)
}

if let i = arguments.firstIndex(of: "--liste-onizleme"), i + 1 < arguments.count {
    MainActor.assumeIsolated {
        _ = NSApplication.shared
        PaydaListPreview.run(path: arguments[i + 1])
    }
    exit(0)
}

if arguments.contains("--kart-yeri-sinama") {
    let code = MainActor.assumeIsolated {
        _ = NSApplication.shared
        return CardPlacementCheck.run()
    }
    exit(code)
}

if let i = arguments.firstIndex(of: "--arac-kutusu-onizleme"), i + 1 < arguments.count {
    let success = MainActor.assumeIsolated {
        _ = NSApplication.shared
        // İsteğe bağlı: bölüm adı (ör. awake); "--acik" ile Sürekli açık bu önizleme süresince açılır.
        let section = arguments.dropFirst(i + 2).first.flatMap(HubSection.resolve) ?? .home
        let sample = arguments.contains("--acik")
        let apps = [WatchedApp(bundleID: "com.apple.finder", name: "Finder", path: "/System/Library/CoreServices/Finder.app"),
                    WatchedApp(bundleID: "com.apple.Safari", name: "Safari", path: "/Applications/Safari.app")]
        if sample {   // örnek: anahtar açık, iki uygulama (biri açık), fare açık; bitince geri alınır
            KeepAwake.shared.set(true, remember: false)
            apps.forEach(KeepAwake.shared.addApp)
            KeepAwake.shared.updateRunning(["com.apple.finder"])
            KeepAwake.shared.setJiggle(true)
        }
        let written = ToolboxPreview.write(arguments[i + 1], section: section)
        if sample {
            apps.forEach { KeepAwake.shared.removeApp(bundleID: $0.bundleID) }
            KeepAwake.shared.setJiggle(false)
        }
        return written
    }
    exit(success ? 0 : 1)
}

if let i = arguments.firstIndex(of: "--payda-form-onizleme"), i + 1 < arguments.count {
    MainActor.assumeIsolated {
        _ = NSApplication.shared
        PaydaFormPreview.run(directory: arguments[i + 1])
    }
    exit(0)
}

if let i = arguments.firstIndex(of: "--liste-sinama"), i + 1 < arguments.count {
    // Sohbet listesinin görünen satırları (numaralar maskeli; yalnız sınama).
    MainActor.assumeIsolated {
        guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: arguments[i + 1]).first else { return }
        var times: [Double] = []
        var last: (window: CGRect, rows: [ChatListRow])?
        for _ in 0..<5 {
            let start = Date()
            last = ChatIdentityReader.listRows(app)
            times.append(Date().timeIntervalSince(start) * 1000)
        }
        let headerStart = Date()
        _ = ChatIdentityReader.read(app)
        print("liste okuma süreleri (ms): \(times.map { Int($0) }), başlık okuma: \(Int(Date().timeIntervalSince(headerStart) * 1000)) ms")
        guard let result = last else { print("liste okunamadı"); return }
        print("görünen satır: \(result.rows.count)")
        for row in result.rows.prefix(12) {
            print("  y=\(Int(row.frame.minY - result.window.minY)) …\(row.phone.suffix(2)) saat=\(row.time.map { $0.range(of: #"^\d"#, options: .regularExpression) != nil ? "99:99" : "gün" } ?? "yok")")
        }
    }
    exit(0)
}

if let i = arguments.firstIndex(of: "--sohbet-sinama"), i + 1 < arguments.count {
    // Öndeki/verilen uygulamanın sohbet kimliğini okur (yalnız sınama; hiçbir şey yazmaz).
    MainActor.assumeIsolated {
        let app = NSRunningApplication.runningApplications(withBundleIdentifier: arguments[i + 1]).first
        let identity = app.flatMap { ChatIdentityReader.read($0) }
        print("uygulama=\(identity?.appName ?? "-") numara=\(identity?.phone ?? "yok") kişi-adı=\(identity?.chatName == nil ? "yok" : "var (\(identity!.chatName!.count) karakter)") hesap-anahtarı=\(identity.map { $0.accountKey.isEmpty ? "yok" : "var (\($0.accountKey.count) karakter)" } ?? "-")")
    }
    exit(0)
}

if let i = arguments.firstIndex(of: "--izin-sinama"), i + 1 < arguments.count {
    let path = arguments[i + 1]
    let code: Int32 = MainActor.assumeIsolated {
        let permissions = GozcuPermissions()
        permissions.refresh()
        let report = """
        uygulama=\(permissions.applicationURL.path)
        erişilebilirlik=\(permissions.accessibilityGranted)
        ekranKaydı=\(permissions.screenRecordingGranted)
        """
        do { try report.write(toFile: path, atomically: true, encoding: .utf8); return 0 }
        catch { return 1 }
    }
    exit(code)
}

if let i = arguments.firstIndex(of: "--guncelleme-sinama") {
    let installed = URL(fileURLWithPath: i + 1 < arguments.count ? arguments[i + 1] : "/Applications/Gozcu.app")
    let done = DispatchSemaphore(value: 0)
    nonisolated(unsafe) var code: Int32 = 1
    Task { @MainActor in
        code = await Updater.selfCheck(installed: installed)
        done.signal()
    }
    while done.wait(timeout: .now()) == .timedOut { RunLoop.main.run(until: Date().addingTimeInterval(0.05)) }
    exit(code)
}

if let i = arguments.firstIndex(of: "--payda-sinama"), i + 1 < arguments.count {
    let seed = arguments[i + 1]
    let done = DispatchSemaphore(value: 0)
    nonisolated(unsafe) var code: Int32 = 1
    Task { @MainActor in
        code = await PaydaLiveCheck.run(seedPath: seed)
        done.signal()
    }
    while done.wait(timeout: .now()) == .timedOut { RunLoop.main.run(until: Date().addingTimeInterval(0.05)) }
    exit(code)
}

MainActor.assumeIsolated {
    let app = NSApplication.shared
    let delegate = AppDelegate()
    app.delegate = delegate
    app.setActivationPolicy(.accessory)   // Dock'ta görünmez; yalnız menü çubuğu
    withExtendedLifetime(delegate) { app.run() }
}
