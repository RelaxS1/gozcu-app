import Darwin
import Foundation
import GozcuCore

// XCTest yok (yalnız Command Line Tools) → çalıştırılabilir test hedefi.
//   swift run GozcuTests            hızlı kapı: ayrıştırıcılar + canlı süreç tarama/kapatma
//   swift run GozcuTests --canli    ek olarak gerçek launchd uçtan uca (geçici ajan yükler/siler)

var passed = 0
var failed = 0

func check(_ cond: @autoclosure () -> Bool, _ what: String, line: Int = #line) {
    if cond() {
        passed += 1
    } else {
        failed += 1
        print("  ✗ BAŞARISIZ (satır \(line)): \(what)")
    }
}

func section(_ name: String) { print("• \(name)") }

do {
    section("kararlı sürüm bilgisi ve kurulum paketi")
    let withoutPackage = Data(#"{"tag_name":"v3.0.0","assets":[]}"#.utf8)
    let release = ReleaseUpdate.readPublished(withoutPackage, assetPrefix: "Gozcu-Mac-", assetSuffix: ".zip")
    check(release?.version == "3.0.0" && release?.package == nil, "eksik paket kararlı sürüm etiketini geçersiz kılmaz")
    check(ReleaseUpdate.parse(withoutPackage, assetPrefix: "Gozcu-Mac-", assetSuffix: ".zip") == nil,
          "doğrulanacak paket yokken indirme adayı oluşmaz")
    let draft = Data(#"{"tag_name":"v3.1.0","draft":true,"assets":[]}"#.utf8)
    check(ReleaseUpdate.readPublished(draft, assetPrefix: "Gozcu-Mac-", assetSuffix: ".zip") == nil,
          "taslak, kararlı sürüm olarak kabul edilmez")
}

do {
    section("Ferdium: Telegram bildirimi")
    let recipe = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-ferdium-\(UUID().uuidString)")
    defer { try? FileManager.default.removeItem(at: recipe) }
    let file = recipe.appendingPathComponent("user.js")
    func put(_ name: String, _ text: String) { try? text.write(to: recipe.appendingPathComponent(name), atomically: true, encoding: .utf8) }
    func apply(_ on: Bool = true) -> FerdiumTelegramFix.Status { FerdiumTelegramFix.apply(to: recipe, enabled: on) }
    check(apply() == .noTelegram, "Telegram servisi yoksa hiçbir şey yazılmaz")
    try? FileManager.default.createDirectory(at: recipe, withIntermediateDirectories: true)
    put("package.json", #"{"id":"whatsapp"}"#)
    check(apply() == .noTelegram, "başka servisin klasörüne yazılmaz")
    put("package.json", #"{"id":"telegram","version":"3.4.5"}"#)
    put("webview.js", "module.exports = () => {};")
    check(apply() == .written && apply() == .installed, "düzeltme bir kez yazılır, sonra yerinde bulunur")
    put("user.js", FerdiumTelegramScript.text.replacingOccurrences(of: "surum 2", with: "surum 1"))
    check(apply() == .written && apply() == .installed, "eski sürümü yenilenir")
    check(apply(false) == .removed && !FileManager.default.fileExists(atPath: file.path), "kapatılınca silinir")
    put("user.js", "module.exports = (config, Ferdium) => {\n  // Write your scripts here\n  console.log(\"Hello, World!\", config);\n};\n")
    check(apply() == .written, "Ferdium'un boş örneğinin yerine yazılır")
    put("user.js", "module.exports = () => { /* benim */ };")
    check(apply() == .ownScript && apply(false) == .removed && FileManager.default.fileExists(atPath: file.path), "kullanıcının kendi dosyasına dokunulmaz")
    put("user.js", FerdiumTelegramScript.text)
    put("webview.js", "x = 'showMessageNotification'")
    check(apply() == .written && apply() == .installed && ((try? String(contentsOf: file, encoding: .utf8))?.contains("fixNotifications = false") ?? false),
          "Ferdium bildirimi kendisi düzeltince yalnız liste işareti kalır")
    let shared = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../windows/Gozcu.Core/ferdium-telegram.js")
    let windows = (try? String(contentsOf: shared, encoding: .utf8))?.replacingOccurrences(of: "\r\n", with: "\n")
    check(windows == FerdiumTelegramScript.text, "Mac ve Windows aynı düzeltmeyi yazar")
}

do {
    section("sessiz güncelleme")
    check(AutoUpdate.isGameWindow(layer: 0, width: 800, height: 600) && !AutoUpdate.isGameWindow(layer: 25, width: 1920, height: 30)
          && !AutoUpdate.isGameWindow(layer: 0, width: 1920, height: 30), "Roblox yalnız penceresi varken oyunda sayılır")
    for (waited, idle, busy, expected) in [(0.0, 30.0, false, false), (0, 60, false, true), (900, 3, false, false), (900, 5, false, true),
                                           (3600, 0, false, true), (3600, 3600, true, false), (7200, 60, true, false), (7200, 600, true, true)] {
        check(AutoUpdate.mayInstall(waited: waited, idle: idle, busy: busy) == expected,
              "\(Int(waited)) sn bekledi, \(Int(idle)) sn dokunulmadı\(busy ? ", iş açık" : "") → \(expected ? "kur" : "bekle")")
    }
    var attempts = AutoUpdate.Attempts()
    let now = Date()
    check(attempts.begin("3.7.0", now: now) && attempts.begin("3.7.0", now: now) && !attempts.begin("3.7.0", now: now),
          "kurulamayan sürüm iki kezden sonra kendiliğinden denenmez")
    check(attempts.allows("3.7.1", now: now) && attempts.allows("3.7.0", now: now.addingTimeInterval(6 * 3600)), "yeni sürüm ya da 6 saat sonrası yeniden denenir")
}

/// MOCK — yalnız birim testinde: komutları çalıştırmaz, kaydeder.
final class RecordingRunner: CommandRunner {
    var calls: [(cmds: [Cmd], admin: Bool)] = []
    var result = ShellResult(status: 0)
    func run(_ cmds: [Cmd], admin: Bool, prompt: String) -> ShellResult {
        calls.append((cmds, admin))
        return result
    }
}

/// Yönetici isteyen her şeyi REDDEDER (test hiçbir zaman parola penceresi açmasın);
/// yönetici istemeyenleri gerçekten çalıştırır.
final class NoAdminRunner: CommandRunner {
    let real = SystemCommandRunner()
    var adminRequests = 0
    func run(_ cmds: [Cmd], admin: Bool, prompt: String) -> ShellResult {
        if admin {
            adminRequests += 1
            return ShellResult(status: 1, err: "test: yönetici yolu kapalı")
        }
        return real.run(cmds, admin: false, prompt: prompt)
    }
}

let tmpRoot = FileManager.default.temporaryDirectory
    .appendingPathComponent("gozcu-test-\(getpid())", isDirectory: true)
try? FileManager.default.createDirectory(at: tmpRoot, withIntermediateDirectories: true)

// MARK: - ps ayrıştırma

section("ps ayrıştırma")
do {
    let text = """
        1     0     0  28064   0.3 /sbin/launchd
     1278     1    88 412000  12.5 /System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer
     4321     1   501 150000   3,5 /Applications/Çoklu WhatsApp.app/Contents/MacOS/Çoklu WhatsApp
     4400  4321   501  90000   1.0 /Applications/Çoklu WhatsApp.app/Contents/Frameworks/Helper (Renderer).app/Contents/MacOS/Helper (Renderer)
      bozuk satır
     5000     1   501      0   0.0 (zsh)
    """
    let p = PSParser.parse(text)
    check(p.count == 5, "5 geçerli satır (bulunan \(p.count))")
    check(p[0] == ProcRaw(pid: 1, ppid: 0, uid: 0, rssKB: 28064, cpu: 0.3, path: "/sbin/launchd"), "launchd satırı")
    check(p[2].path == "/Applications/Çoklu WhatsApp.app/Contents/MacOS/Çoklu WhatsApp", "boşluklu + Türkçe yol korunur")
    check(p[2].cpu == 3.5, "virgüllü ondalık da okunur")
    check(p[3].name == "Helper (Renderer)", "ad = son yol bileşeni")
}

// MARK: - Gruplama

section("gruplama ve sınıflandırma")
do {
    let procs = [
        ProcRaw(pid: 1, ppid: 0, uid: 0, rssKB: 100, cpu: 0, path: "/sbin/launchd"),
        ProcRaw(pid: 100, ppid: 1, uid: 88, rssKB: 400, cpu: 10, path: "/System/Library/PrivateFrameworks/SkyLight.framework/Resources/WindowServer"),
        ProcRaw(pid: 200, ppid: 1, uid: 501, rssKB: 1000, cpu: 5, path: "/Applications/Tarayici.app/Contents/MacOS/Tarayici"),
        ProcRaw(pid: 201, ppid: 200, uid: 501, rssKB: 500, cpu: 2, path: "/Applications/Tarayici.app/Contents/Frameworks/H.app/Contents/MacOS/H"),
        // XPC servisi: launchd'nin çocuğu ama paket yolu uygulamanın içinde
        ProcRaw(pid: 202, ppid: 1, uid: 501, rssKB: 250, cpu: 1, path: "/Applications/Tarayici.app/Contents/XPCServices/X.xpc/Contents/MacOS/X"),
        // Uygulamanın başlattığı yabancı ikili: ata zinciriyle sahiplenilir
        ProcRaw(pid: 203, ppid: 201, uid: 501, rssKB: 50, cpu: 0, path: "/opt/homebrew/bin/ffmpeg"),
        ProcRaw(pid: 300, ppid: 1, uid: 501, rssKB: 300, cpu: 1, path: "/Applications/Arac.app/Contents/MacOS/Arac"),
        ProcRaw(pid: 301, ppid: 1, uid: 501, rssKB: 100, cpu: 1, path: "/Applications/Arac.app/Contents/Helpers/yardimci"),
        ProcRaw(pid: 400, ppid: 1, uid: 0, rssKB: 80, cpu: 0, path: "/Library/PrivilegedHelperTools/com.ornek.helper"),
        ProcRaw(pid: 500, ppid: 1, uid: 501, rssKB: 70, cpu: 0, path: "/opt/homebrew/bin/node"),
        ProcRaw(pid: 501, ppid: 1, uid: 501, rssKB: 70, cpu: 0, path: "/opt/homebrew/bin/node"),
        ProcRaw(pid: 600, ppid: 1, uid: 501, rssKB: 60, cpu: 0, path: "/usr/libexec/rapportd"),
        ProcRaw(pid: 601, ppid: 1, uid: 501, rssKB: 20, cpu: 0, path: "/bin/bash"),
        // Betiğin çocukları (sleep, alt kabuk) betiğin satırına eklenir
        ProcRaw(pid: 602, ppid: 601, uid: 501, rssKB: 5, cpu: 0, path: "/bin/sleep"),
        ProcRaw(pid: 603, ppid: 602, uid: 501, rssKB: 5, cpu: 0, path: "/usr/bin/curl"),
        ProcRaw(pid: 999, ppid: 1, uid: 501, rssKB: 10, cpu: 0, path: "/Applications/Gozcu.app/Contents/MacOS/Gozcu"),
        // Gözcü'nün kendi çocuğu Gözcü'ye yapışmaz, kendi satırını alır
        ProcRaw(pid: 1000, ppid: 999, uid: 501, rssKB: 5, cpu: 0, path: "/usr/local/bin/yardimci"),
    ]
    let apps = [
        AppInfo(pid: 200, name: "Tarayıcı", bundleID: "com.ornek.tarayici", bundlePath: "/Applications/Tarayici.app", isRegular: true),
        AppInfo(pid: 300, name: "Araç", bundleID: "com.ornek.arac", bundlePath: "/Applications/Arac.app", isRegular: false),
    ]
    let argv: [Int32: [String]] = [
        500: ["node", "/Users/x/proje/sunucu.js"], 501: ["node", "--inspect", "/Users/x/diger/isci.js"],
        601: ["bash", "-c", "while true; do sleep 1; done"],
    ]
    let snap = Grouper.group(
        procs: procs, apps: apps, memory: { $0.rssKB * 1024 }, gpu: [201: 30, 100: 12],
        myUID: 501, myPID: 999, home: "/Users/x", arguments: { argv[$0] ?? [] })

    check(snap.apps.count == 1, "yalnız 'regular' uygulama Uygulamalar'da")
    let app = snap.apps.first
    check(app?.pids.sorted() == [200, 201, 202, 203], "yardımcı + XPC + çocuk süreç uygulamaya eklenir (\(app?.pids ?? []))")
    check(app?.memBytes == 1800 * 1024, "bellek toplamı")
    check(app?.cpu == 8 && app?.gpu == 30, "CPU/GPU toplamı")
    check(app?.detail == "4 süreç", "ayrıntı metni")

    let ins = Dictionary(uniqueKeysWithValues: snap.installed.map { ($0.name, $0) })
    check(ins["Arac"]?.pids.sorted() == [300, 301], "arka plan uygulaması paket köküne göre gruplanır")
    check(ins["com.ornek.helper"]?.needsAdmin == true, "root süreci yönetici ister")
    check(ins["sunucu.js"] != nil && ins["isci.js"] != nil, "yorumlayıcılar betik adına göre ayrılır")
    check(ins["sunucu.js"]?.detail == "node", "betik satırında yorumlayıcı adı")
    check(ins.keys.contains { $0.hasPrefix("while true") }, "bash -c komutu etiket olur")
    let tree = snap.installed.first { $0.name.hasPrefix("while true") }
    check(tree?.pids.sorted() == [601, 602, 603] && tree?.memBytes == 30 * 1024, "süreç ağacı tek satırda toplanır (\(tree?.pids ?? []))")
    check(!ins.keys.contains("sleep") && !ins.keys.contains("curl"), "çocuk süreçler ayrı satır açmaz")
    check(ins["yardimci"]?.pids == [1000], "Gözcü'nün çocuğu kendi satırında")
    check(!snap.installed.contains { $0.pids.contains(999) } && !snap.apps.contains { $0.pids.contains(999) },
          "Gözcü kendini listelemez")

    let sys = Dictionary(uniqueKeysWithValues: snap.system.map { ($0.name, $0) })
    check(sys["WindowServer"]?.protected == true, "WindowServer korumalı")
    check(sys["launchd"]?.protected == true, "launchd korumalı")
    check(sys["rapportd"]?.protected == false && sys["rapportd"]?.kind == .system, "sıradan sistem ajanı korumasız ama 'sistem'")
    check(sys["WindowServer"]?.gpu == 12, "sistem sürecinde GPU")
    check(snap.total == procs.count, "toplam süreç sayısı")

    check(Grouper.isSystem(path: "/bin/bash", uid: 501) == false, "kullanıcının bash'i sistem değil")
    check(Grouper.isSystem(path: "/bin/bash", uid: 0) == true, "root'un bash'i sistem")
    check(Grouper.isSystem(path: "/usr/local/bin/x", uid: 0) == false, "/usr/local sistem değil")
    check(Grouper.bundleRoot(of: "/A/B.app/Contents/C.app/Contents/MacOS/c") == "/A/B.app", "en dış paket")
    check(Grouper.scriptLabel(args: ["python3", "-m", "http.server"]) == "http.server", "python -m modül")
    check(Grouper.scriptLabel(args: ["node"]) == nil, "argümansız yorumlayıcı")
}

// MARK: - Ayrıştırıcılar (bu Mac'ten alınmış gerçek çıktılar)

section("sistem ayrıştırıcıları")
do {
    let svc = Parsers.services("An asterisk (*) denotes that a network service is disabled.\nEthernet\n*Eski VPN\nWi-Fi\n")
    check(svc == ["Ethernet", "Wi-Fi"], "ağ servisleri (devre dışı olan atlanır)")
    check(Parsers.dnsServers("94.140.14.14\n94.140.15.15\n") == ["94.140.14.14", "94.140.15.15"], "elle DNS")
    check(Parsers.dnsServers("There aren't any DNS Servers set on Ethernet.\n").isEmpty, "DNS yok mesajı")
    check(Parsers.dnsServers("2606:4700:4700::1111\n") == ["2606:4700:4700::1111"], "IPv6 DNS")
    check(!Parsers.isAddress("999.1.1.1") && !Parsers.isAddress("rm -rf"), "adres doğrulama reddeder")
    check(Parsers.dnsProvider(for: "94.140.14.14") == "AdGuard DNS", "sağlayıcı adı")
    check(Parsers.dnsProvider(for: "192.168.1.1") == nil, "yerel yönlendirici sağlayıcı değil")

    let dns = """
    DNS configuration

    resolver #1
      nameserver[0] : 94.140.14.14
      nameserver[1] : 94.140.15.15
      flags    : Request A records

    resolver #2
      domain   : local
      nameserver[0] : 10.0.0.1
    """
    check(Parsers.primaryResolver(dns) == ["94.140.14.14", "94.140.15.15"], "yalnız birincil çözümleyici")

    let nc = """
    Available network connection services in the current set (*=enabled):
    * (Disconnected)   5648A4C3-FB15-41C2-A8CB-C330D0C34851 VPN (co.jialeisun.vpnmaster) "VPN Proxy Master"               [VPN:co.jialeisun.vpnmaster]
    * (Connected)      11111111-2222-3333-4444-555555555555 PPP --> L2TP "Ofis"   [PPP:L2TP]
    """
    let vpn = Parsers.vpnConfigs(nc)
    check(vpn.count == 2, "2 VPN yapılandırması (bulunan \(vpn.count))")
    check(vpn.first?.name == "VPN Proxy Master" && vpn.first?.connected == false, "bağlı olmayan VPN")
    check(vpn.first?.bundleID == "co.jialeisun.vpnmaster", "VPN paket kimliği")
    check(vpn.last?.connected == true && vpn.last?.name == "Ofis", "bağlı VPN")

    let proxyOff = "<dictionary> {\n  ExceptionsList : <array> {\n    0 : *.local\n  }\n  FTPPassive : 1\n}\n"
    check(Parsers.proxy(proxyOff).isEmpty, "vekil kapalı")
    let proxyOn = "<dictionary> {\n  HTTPEnable : 1\n  HTTPPort : 8080\n  HTTPProxy : 10.0.0.5\n  SOCKSEnable : 1\n  HTTPSEnable : 0\n}\n"
    let px = Parsers.proxy(proxyOn)
    check(px.kinds == ["HTTP", "SOCKS"] && px.endpoint == "10.0.0.5:8080", "vekil açık (\(px))")

    let se = "1 extension(s)\n--- com.apple.system_extension.cmio (Go to 'System Settings')\nenabled\tactive\tteamID\tbundleID (version)\tname\t[state]\n*\t*\tQ248YREB53\tcom.reincubate.macos.cam.avextension (2.7.2/22847)\tCamera Extension\t[activated enabled]\n"
    let ext = Parsers.systemExtensions(se)
    check(ext.count == 1 && ext[0].bundleID == "com.reincubate.macos.cam.avextension", "sistem uzantısı")
    check(ext.first?.category == "com.apple.system_extension.cmio" && ext.first?.enabled == true
          && ext.first?.state == "activated enabled", "uzantı ayrıntıları")

    let dis = "\n\tdisabled services = {\n\t\t\"com.docker.helper\" => enabled\n\t\t\"com.apple.ftpd\" => disabled\n\t\t\"eski.bicim\" => true\n\t}\n"
    let d = Parsers.disabledServices(dis)
    check(d["com.docker.helper"] == false && d["com.apple.ftpd"] == true && d["eski.bicim"] == true, "engelli servisler")

    let ll = Parsers.launchctlList("PID\tStatus\tLabel\n12239\t0\tcom.sami.robloxac\n-\t78\tcom.sami.tradingd\n")
    check(ll["com.sami.robloxac"] == .some(12239), "çalışan ajan pid")
    check(ll.keys.contains("com.sami.tradingd") && ll["com.sami.tradingd"]! == nil, "yüklü ama çalışmayan ajan")
    check(ll["yok"] == nil, "listede olmayan")

    let hosts = "##\n# Host Database\n127.0.0.1\tlocalhost\n255.255.255.255\tbroadcasthost\n::1             localhost\n0.0.0.0 reklam.example # engel\n10.0.0.9   nas.local\n"
    check(Parsers.customHosts(hosts) == ["0.0.0.0 reklam.example", "10.0.0.9 nas.local"], "özel hosts satırları")
}

// MARK: - Tırnaklama (kök yetkisiyle çalışan komutlara güvenilmez girdi)

section("kabuk tırnaklama — gerçek /bin/sh ile")
do {
    let canary = tmpRoot.appendingPathComponent("enjeksiyon").path
    let nasty = [
        "basit", "boşluk içeren ad", "tek'tırnak", "a'; touch \(canary); echo '",
        "$(touch \(canary))", "`touch \(canary)`", "çift\"tırnak", "ters\\bölü", "satır\nsonu", "; rm -rf ~ #",
    ]
    for s in nasty {
        let r = Shell.run("/bin/sh", ["-c", "printf %s " + Shell.shQuote(s)])
        check(r.out == s, "shQuote değeri aynen korur: \(s.debugDescription)")
    }
    check(!FileManager.default.fileExists(atPath: canary), "enjeksiyon çalışmadı")
    let c = Cmd("/bin/launchctl", ["bootout", "gui/501/a b'c"])
    check(c.quoted == "'/bin/launchctl' 'bootout' 'gui/501/a b'\\''c'", "Cmd.quoted")
    check(Shell.appleScriptString("a\"b\\c") == "\"a\\\"b\\\\c\"", "AppleScript dizesi")
    // OLUMSUZ: takılan komut süresiz bekletmez
    let t0 = Date()
    let slow = Shell.run("/bin/sleep", ["30"], timeout: 1)
    check(Date().timeIntervalSince(t0) < 5 && !slow.ok, "zaman aşımı takılan komutu keser")
    check(Shell.run("/yok/boyle/komut", []).status == -1, "olmayan komut çökmez, hata döner")
}

section("biçimlendirme")
do {
    check(Format.bytes(1_288_490_189) == "1,20 GB", "GB Türkçe ondalık (\(Format.bytes(1_288_490_189)))")
    check(Format.bytes(157_286_400) == "150 MB", "MB")
    check(Format.bytes(5_242_880) == "5,0 MB", "küçük MB")
    check(Format.percent(0.4) == "%<1" && Format.percent(12.6) == "%13" && Format.percent(0) == "%0", "yüzde")
}

// MARK: - Canlı: süreç tarama

section("CANLI süreç taraması (gerçek ps + IOKit)")
let monitor = ProcessMonitor()
do {
    let raw = monitor.rawProcesses()
    check(raw.count > 50, "50'den fazla süreç (bulunan \(raw.count))")
    check(raw.contains { $0.pid == getpid() }, "kendi sürecimiz listede")
    check(raw.contains { $0.pid == 1 && $0.path == "/sbin/launchd" }, "launchd pid 1")
    check((ProcInfo.footprint(of: getpid()) ?? 0) > 1_000_000, "kendi bellek ayak izimiz okunuyor")
    check(ProcInfo.footprint(of: 1) == nil, "root sürecinin ayak izi reddedilir → RSS'e düşülür")
    check(ProcInfo.arguments(of: getpid()).first?.hasSuffix("GozcuTests") == true, "argv okunuyor")
    check(ProcInfo.path(of: 1) == "/sbin/launchd", "root sürecinin tam yolu okunuyor")
    check(ProcInfo.path(of: 99_999_999) == nil, "olmayan pid → nil")
    check(raw.allSatisfy { $0.path.hasPrefix("/") || $0.pid == 0 || ProcInfo.path(of: $0.pid) == nil }, "kısa adlar tam yola çevrildi")

    _ = monitor.snapshot(apps: [])
    usleep(400_000)
    let snap = monitor.snapshot(apps: [])
    check(snap.total > 50 && snap.apps.isEmpty, "uygulama listesi verilmeyince her şey arka planda")
    check(snap.system.contains { $0.name == "WindowServer" && $0.protected && $0.needsAdmin }, "WindowServer: sistem + korumalı + yönetici")
    check(snap.system.contains { $0.name == "launchd" && $0.protected }, "launchd korumalı")
    let ids = (snap.installed + snap.system).map(\.id)
    check(Set(ids).count == ids.count, "grup kimlikleri benzersiz")
    let grouped = (snap.installed + snap.system).reduce(0) { $0 + $1.pids.count }
    check(abs(snap.total - grouped) <= 2, "her süreç bir gruba düşer (\(grouped)/\(snap.total); fark = kendimiz + pid 0)")
    let gpuTop = (snap.system + snap.installed).max { $0.gpu < $1.gpu }
    print("  bilgi: \(snap.total) süreç → \(snap.installed.count) yüklü grup, \(snap.system.count) sistem grubu; "
          + "GPU toplam \(monitor.lastGPUTotal.map { Format.percent($0) } ?? "okunamadı"), "
          + "en çok GPU: \(gpuTop?.name ?? "-") \(Format.percent(gpuTop?.gpu ?? 0))")
    if let t = monitor.lastGPUTotal { check(t >= 0 && t <= 100, "GPU toplamı 0–100") }
    check((snap.system + snap.installed).allSatisfy { $0.gpu >= 0 && $0.gpu <= 100 }, "süreç GPU yüzdeleri 0–100")
    check(!GPUSampler.readRaw().perPID.isEmpty, "IOKit'ten süreç başına GPU sayaçları okunuyor")
    check(GPUSampler.pid(fromCreator: "pid 1278, WindowServer") == 1278 && GPUSampler.pid(fromCreator: "x") == nil, "GPU sahibi ayrıştırma")

    let sys = SystemSampler()
    _ = sys.sample(gpu: nil)
    usleep(300_000)
    let s = sys.sample(gpu: monitor.lastGPUTotal)
    check(s.memTotal >= 4 * 1_073_741_824 && s.memUsed > 0 && s.memUsed < s.memTotal,
          "bellek: \(Format.gigabytes(s.memUsed)) / \(Format.gigabytes(s.memTotal)) GB")
    check(s.cpu >= 0 && s.cpu <= 100, "CPU yüzdesi 0–100 (\(Format.percent(s.cpu)))")
    print("  bilgi: RAM \(Format.gigabytes(s.memUsed))/\(Format.gigabytes(s.memTotal)) GB, CPU \(Format.percent(s.cpu))")
}

// MARK: - Canlı: kapatma

section("CANLI kapatma (gerçek süreç) + olumsuz yollar")
do {
    func spawnSleep() -> Process {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sleep")
        p.arguments = ["600"]
        try! p.run()
        return p
    }
    let actions = ProcessActions(runner: NoAdminRunner())

    let a = spawnSleep()
    check(ProcessActions.isAlive(a.processIdentifier), "kurban süreç çalışıyor")
    check(monitor.rawProcesses().contains { $0.pid == a.processIdentifier && $0.path == "/bin/sleep" }, "tarama kurbanı görüyor")
    check(actions.terminate(pids: [a.processIdentifier], force: false, protected: false, name: "sleep") == .ok, "SIGTERM → ok")
    a.waitUntilExit()
    check(a.terminationReason == .uncaughtSignal && a.terminationStatus == SIGTERM, "süreç gerçekten SIGTERM ile öldü")

    let b = spawnSleep()
    check(actions.terminate(pids: [b.processIdentifier], force: true, protected: false, name: "sleep") == .ok, "zorla kapat → ok")
    b.waitUntilExit()
    check(b.terminationStatus == SIGKILL, "süreç SIGKILL ile öldü")

    // OLUMSUZ: artık olmayan süreç
    check(actions.terminate(pids: [b.processIdentifier], force: false, protected: false, name: "sleep") == .notFound, "ölü pid → notFound")
    // OLUMSUZ: korumalı süreç reddedilir, sinyal gönderilmez
    if case .refused = actions.terminate(pids: [1], force: true, protected: true, name: "launchd") { passed += 1 } else {
        failed += 1; print("  ✗ korumalı süreç reddedilmedi")
    }
    // OLUMSUZ: pid 1 ve kendi pid'imiz korumasız işaretlense bile süzülür
    if case .refused = actions.terminate(pids: [1, getpid(), 0, -1], force: true, protected: false, name: "x") { passed += 1 } else {
        failed += 1; print("  ✗ pid 1/kendi pid süzülmedi")
    }
    check(ProcessActions.isAlive(getpid()) && ProcessActions.isAlive(1), "biz ve launchd hâlâ ayaktayız")

    // Root süreci: çekirdek EPERM döner (sinyal ULAŞMAZ) → yönetici yoluna düşer.
    // MOCK çalıştırıcı: komut yalnız kaydedilir, yürütülmez.
    let rootProcs = monitor.rawProcesses().filter { $0.uid == 0 && $0.pid > 100 }
    if let rootProc = rootProcs.first(where: { $0.name == "syslogd" }) ?? rootProcs.first {
        let rec = RecordingRunner()
        let o = ProcessActions(runner: rec).terminate(pids: [rootProc.pid], force: false, protected: false, name: rootProc.name)
        check(o == .ok && rec.calls.count == 1 && rec.calls[0].admin, "root süreci → tek yönetici isteği (mock)")
        check(rec.calls.first?.cmds == [Cmd("/bin/kill", ["-TERM", String(rootProc.pid)])], "yönetici komutu doğru kuruldu")
        check(ProcessActions.isAlive(rootProc.pid), "root süreci dokunulmadan duruyor")

        rec.result = ShellResult(status: 1, err: "execution error: User canceled. (-128)")
        check(ProcessActions(runner: rec).terminate(pids: [rootProc.pid], force: true, protected: false, name: "x") == .cancelled,
              "parola penceresinde Vazgeç → cancelled")
        rec.result = ShellResult(status: 1, err: "kill: 1: Operation not permitted")
        if case .failed(let m) = ProcessActions(runner: rec).terminate(pids: [rootProc.pid], force: true, protected: false, name: "x") {
            check(m.contains("not permitted"), "yönetici hatası kullanıcıya iletilir")
        } else { failed += 1; print("  ✗ yönetici hatası failed dönmedi") }
    } else {
        failed += 1; print("  ✗ test için root süreci bulunamadı")
    }
}

// MARK: - Durum deposu

section("durum deposu")
do {
    let dir = tmpRoot.appendingPathComponent("depo")
    let s1 = StateStore(directory: dir)
    check(!s1.baselineDone && s1.removed.isEmpty, "boş başlangıç")
    s1.establishBaseline(["a", "b"])
    s1.establishBaseline(["c"])
    check(s1.isAcknowledged("a") && !s1.isAcknowledged("c"), "temel çizgi yalnız ilk taramada kurulur")
    s1.acknowledge(["c"])
    s1.addRemoved(RemovedRecord(id: "r1", kind: .dns, title: "DNS · Wi-Fi", date: Date(), service: "Wi-Fi", servers: ["1.1.1.1"]))
    let s2 = StateStore(directory: dir)
    check(s2.baselineDone && s2.isAcknowledged("c") && s2.removed.first?.servers == ["1.1.1.1"], "diske yazılıp geri okunur")
    s2.dropRemoved(id: "r1")
    check(StateStore(directory: dir).removed.isEmpty, "kayıt silme kalıcı")
    // OLUMSUZ: bozuk dosya çökertmez
    try? "{bozuk".write(to: dir.appendingPathComponent("durum.json"), atomically: true, encoding: .utf8)
    check(StateStore(directory: dir).baselineDone == false, "bozuk durum dosyası → temiz başlangıç")
}

// MARK: - Sistem eylemleri (ağ ayarları: MOCK — gerçek DNS'e dokunulmaz)

section("ağ eylemleri (MOCK çalıştırıcı — kullanıcının DNS/vekil ayarına dokunulmaz)")
do {
    let store = StateStore(directory: tmpRoot.appendingPathComponent("ag"))
    let rec = RecordingRunner()
    let act = SystemActions(runner: rec, store: store, uid: 501)
    check(act.resetDNS(service: "Wi-Fi", servers: ["94.140.14.14", "94.140.15.15"]) == .ok, "DNS sıfırla")
    check(rec.calls.first?.cmds == [Cmd("/usr/sbin/networksetup", ["-setdnsservers", "Wi-Fi", "empty"])] && rec.calls.first?.admin == false,
          "önce yöneticisiz denenir, doğru komut")
    check(store.removed.first?.kind == .dns && store.removed.first?.servers == ["94.140.14.14", "94.140.15.15"], "eski DNS geri alma için saklandı")
    rec.calls = []
    let dnsRecord = store.removed[0]
    check(act.restore(dnsRecord) == .ok && store.removed.isEmpty, "DNS geri al")
    check(rec.calls.first?.cmds == [Cmd("/usr/sbin/networksetup", ["-setdnsservers", "Wi-Fi", "94.140.14.14", "94.140.15.15"])], "geri alma komutu")

    // networksetup yetki isterse yönetici yoluna düşer
    rec.calls = []
    rec.result = ShellResult(status: 0, out: "** Error: Command requires admin privileges.")
    _ = act.resetDNS(service: "Wi-Fi", servers: ["1.1.1.1"])
    check(rec.calls.count == 2 && rec.calls[1].admin, "yetki hatası → yönetici penceresi")
    rec.result = ShellResult(status: 0)

    if case .refused = act.resetDNS(service: "", servers: ["1.1.1.1"]) { passed += 1 } else {
        failed += 1; print("  ✗ yazılımın atadığı DNS için sıfırlama reddedilmedi")
    }
    rec.calls = []
    check(act.disableProxy(services: ["Wi-Fi", "Ethernet"]) == .ok && rec.calls.first?.cmds.count == 8, "vekil kapatma: servis başına 4 komut")
    if case .failed = act.disableProxy(services: []) { passed += 1 } else { failed += 1; print("  ✗ servis yokken vekil kapatma başarısız olmalı") }
    rec.calls = []
    _ = act.disconnectVPN(VPNConfig(id: "ABC", name: "v", connected: true, status: "Connected", bundleID: nil))
    check(rec.calls.first?.cmds == [Cmd("/usr/sbin/scutil", ["--nc", "stop", "ABC"])], "VPN kesme komutu")
}

// MARK: - Başlangıç kaydı yaşam döngüsü — dosya tarafı gerçek, yönetici yolu kapalı

section("başlangıç kaydı: tara → kaldır → geri al (geçici klasör, gerçek dosya)")
let fixtureDir = tmpRoot.appendingPathComponent("LaunchAgents")
try? FileManager.default.createDirectory(at: fixtureDir, withIntermediateDirectories: true)
let testLabel = "com.sami.gozcu.sinama"
let testPlist = fixtureDir.appendingPathComponent("\(testLabel).plist").path
func writeFixture() {
    let plist: [String: Any] = ["Label": testLabel, "ProgramArguments": ["/bin/sleep", "600"], "RunAtLoad": true]
    let data = try! PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0)
    FileManager.default.createFile(atPath: testPlist, contents: data)
}
do {
    writeFixture()
    try? "bu bir plist değil".write(toFile: fixtureDir.appendingPathComponent("bozuk.plist").path, atomically: true, encoding: .utf8)
    let store = StateStore(directory: tmpRoot.appendingPathComponent("baslangic"))
    let runner = NoAdminRunner()
    let scanner = SystemScanner(runner: runner, store: store,
                                locations: [LaunchLocation(directory: fixtureDir.path, domain: .user)])
    scanner.includeNetwork = false
    let first = scanner.scan(runningPaths: [])
    check(first.count == 1, "bozuk plist atlanır, geçerli olan bulunur (\(first.count))")
    guard case .launch(let li)? = first.first?.payload else { fatalError("launch öğesi yok") }
    check(li.label == testLabel && li.program == "/bin/sleep" && li.runAtLoad && !li.keepAlive, "plist alanları")
    check(li.state == .unloaded, "henüz yüklenmemiş (\(li.state))")
    check(first[0].isNew == false, "ilk taramadaki öğe 'bilinen' sayılır")

    // Sonradan beliren öğe YENİ işaretlenir, onaylanınca işaret kalkar
    let other = fixtureDir.appendingPathComponent("com.ornek.sonradan.plist").path
    let d2 = try! PropertyListSerialization.data(
        fromPropertyList: ["Label": "com.ornek.sonradan", "Program": "/usr/local/bin/x", "KeepAlive": true],
        format: .xml, options: 0)
    FileManager.default.createFile(atPath: other, contents: d2)
    let second = scanner.scan(runningPaths: ["/usr/local/bin/x"])
    func sonradan(_ items: [SystemItem]) -> SystemItem? {
        items.first { if case .launch(let l) = $0.payload { return l.label == "com.ornek.sonradan" }; return false }
    }
    let newItem = sonradan(second)
    check(newItem?.title == "x" && newItem?.detail.hasPrefix("com.ornek.sonradan · ") == true, "başlık = program adı, ayrıntı = etiket")
    check(newItem?.isNew == true, "sonradan eklenen öğe YENİ")
    check(newItem?.state == .active("Çalışıyor"), "program yolu çalışan süreçle eşleşince 'Çalışıyor'")
    check(newItem?.detail.contains("sürekli açık") == true, "KeepAlive ayrıntıda")
    let act = SystemActions(runner: runner, store: store)
    if let n = newItem { act.acknowledge(n) }
    check(sonradan(scanner.scan(runningPaths: []))?.isNew == false, "İzin ver → YENİ kalkar")
    check(SystemScanner.friendlyName(label: "a.b", program: "/Applications/Cloudflare WARP.app/Contents/Resources/CloudflareWARP") == "Cloudflare WARP", "paket adı başlık olur")
    check(SystemScanner.friendlyName(label: "com.sami.x", program: "/bin/bash") == "com.sami.x", "betikte etiket korunur")
    check(SystemScanner.friendlyName(label: "com.sami.x", program: nil) == "com.sami.x", "program yoksa etiket")
    try? FileManager.default.removeItem(atPath: other)

    check(act.remove(li) == .ok, "kaldır")
    check(!FileManager.default.fileExists(atPath: testPlist), "plist yerinden kalktı")
    let rec = store.removed.first
    check(rec?.storedPath.map { FileManager.default.fileExists(atPath: $0) } == true, "karantinada saklanıyor")
    check(scanner.scan(runningPaths: []).isEmpty, "taramada artık yok")

    if let rec {
        // OLUMSUZ: aynı yere yeni dosya gelmişse geri alma üzerine yazmaz
        writeFixture()
        if case .refused = act.restore(rec) { passed += 1 } else { failed += 1; print("  ✗ üzerine yazma engellenmedi") }
        try? FileManager.default.removeItem(atPath: testPlist)
        check(store.removed.count == 1, "reddedilen geri alma kaydı silmez")

        // OLUMSUZ: saklanan dosya kaybolmuşsa dürüstçe başarısız olur, sahipsiz kayıt düşer
        let stored = rec.storedPath ?? ""
        try? FileManager.default.moveItem(atPath: stored, toPath: stored + ".tut")
        if case .failed = act.restore(rec) { passed += 1 } else { failed += 1; print("  ✗ saklanan dosya yokken geri alma başarısız olmalı") }
        check(store.removed.isEmpty, "sahipsiz kayıt listeden düşer")
    }

    // Kök alanındaki öğe: yönetici yolu istenir (burada reddedilir) → dosya yerinde kalır
    writeFixture()
    let rootItem = LaunchItem(label: testLabel, plistPath: testPlist, program: "/bin/sleep", domain: .system,
                              runAtLoad: true, keepAlive: false, state: .loaded)
    let before = runner.adminRequests
    if case .failed = act.remove(rootItem) { passed += 1 } else { failed += 1; print("  ✗ yönetici reddi failed dönmedi") }
    check(runner.adminRequests == before + 1, "sistem servisi için yönetici istendi")
    check(FileManager.default.fileExists(atPath: testPlist) && store.removed.isEmpty, "reddedilince hiçbir şey değişmez")
    try? FileManager.default.removeItem(atPath: testPlist)
}

// MARK: - Canlı: bu Mac'in salt-okunur sistem taraması

section("CANLI sistem taraması (salt okunur, geçici depo)")
do {
    let store = StateStore(directory: tmpRoot.appendingPathComponent("canli-tarama"))
    let scanner = SystemScanner(runner: NoAdminRunner(), store: store)
    let t0 = Date()
    let items = scanner.scan(runningPaths: Set(monitor.rawProcesses().map(\.path)))
    let dt = Date().timeIntervalSince(t0)
    check(Set(items.map(\.id)).count == items.count, "öğe kimlikleri benzersiz")
    check(items.allSatisfy { !$0.isNew }, "ilk tarama: hiçbir şey YENİ değil")
    check(dt < 10, String(format: "tarama süresi makul (%.2f sn)", dt))
    let net = items.filter { $0.section == .network }
    let start = items.filter { $0.section == .startup }.count
    let ext = items.filter { $0.section == .extensions }.count
    print(String(format: "  bilgi: ağ %d, başlangıç %d, uzantı %d öğe — %.2f sn", net.count, start, ext, dt))
    for i in net { print("    · \(i.title) — \(i.detail)") }
    let expected = LaunchLocation.standard.reduce(0) { n, loc in
        n + ((try? FileManager.default.contentsOfDirectory(atPath: loc.directory))?
            .filter { $0.hasSuffix(".plist") }.count ?? 0)
    }
    check(start == expected, "başlangıç öğeleri klasörlerdeki plist sayısıyla eşit (\(start)/\(expected))")
}

// MARK: - Canlı launchd uçtan uca (isteğe bağlı)

if CommandLine.arguments.contains("--canli") {
    section("CANLI launchd uçtan uca: izin ver → engelle → izin ver → kaldır → geri al")
    let uid = getuid()
    let target = "gui/\(uid)/\(testLabel)"
    func cleanup() {
        _ = Shell.run("/bin/launchctl", ["bootout", target])
        _ = Shell.run("/bin/launchctl", ["enable", target])
    }
    cleanup()
    writeFixture()
    let store = StateStore(directory: tmpRoot.appendingPathComponent("launchd"))
    let runner = NoAdminRunner()
    let scanner = SystemScanner(runner: runner, store: store,
                                locations: [LaunchLocation(directory: fixtureDir.path, domain: .user)])
    scanner.includeNetwork = false
    let act = SystemActions(runner: runner, store: store)
    func current() -> LaunchItem? {
        for i in scanner.scan(runningPaths: []) {
            if case .launch(let li) = i.payload, li.label == testLabel { return li }
        }
        return nil
    }
    func pid() -> Int32? { Parsers.launchctlList(Shell.run("/bin/launchctl", ["list"]).out)[testLabel] ?? nil }
    func waitState(_ s: LaunchState) -> Bool {
        for _ in 0..<30 {
            if current()?.state == s { return true }
            usleep(100_000)
        }
        return false
    }
    func step(_ name: String, _ body: (LaunchItem) -> Bool) {
        if let item = current() { check(body(item), name) } else { check(false, name + " (öğe bulunamadı)") }
    }

    check(current()?.state == .unloaded, "başlangıç: yüklü değil")
    step("izin ver → launchd yükledi ve çalıştırdı") { act.allow($0) == .ok && waitState(.running) }
    let pid1 = pid()
    check(pid1.map(ProcessActions.isAlive) == true, "ajan süreci gerçekten çalışıyor (pid \(pid1 ?? -1))")

    step("engelle → durum 'engelli'") { act.block($0) == .ok && waitState(.blocked) }
    check(pid() == nil, "launchd listesinden çıktı")
    usleep(300_000)
    check(pid1.map { !ProcessActions.isAlive($0) } == true, "ajan süreci öldü")
    // OLUMSUZ: engelliyken elle yükleme launchd tarafından reddedilir
    check(!Shell.run("/bin/launchctl", ["bootstrap", "gui/\(uid)", testPlist]).ok, "engelli servis yüklenemez")

    step("izin ver → yeniden çalışıyor") { act.allow($0) == .ok && waitState(.running) }
    step("çalışırken tekrar izin ver zararsız") { act.allow($0) == .ok && current()?.state == .running }

    let pid2 = pid()
    step("kaldır") { act.remove($0) == .ok }
    usleep(400_000)
    check(current() == nil && pid() == nil, "kayıt ve servis gitti")
    check(pid2.map { !ProcessActions.isAlive($0) } == true, "kaldırınca süreç durdu")
    check(store.removed.count == 1, "geri alma kaydı var")

    if let rec = store.removed.first {
        check(act.restore(rec) == .ok && waitState(.running), "geri al → dosya yerinde, servis çalışıyor")
    }
    check(store.removed.isEmpty, "geri alınan kayıt listeden düştü")

    cleanup()
    usleep(300_000)
    check(pid() == nil, "temizlik: test ajanı launchd'de kalmadı")
    try? FileManager.default.removeItem(atPath: testPlist)
}

// MARK: - Almanca cümle düzeltme (saf mantık)
section("Almanca cümle düzeltme")
do {
    typealias G = GermanSentenceFormatter
    check(G.format("Ich gehe jetzt.") == "Ich gehe jetzt", "cümle başı büyük, nokta silinir")
    check(G.format("heute Ich bin da") == "Heute ich bin da", "ortadaki Ich küçülür, ilk kelime büyür")
    check(G.format("ich glaube, dass Ich recht habe") == "Ich glaube dass ich recht habe", "virgül silinir, orta Ich → ich")
    check(G.format("Das ist gut! ich komme. Du auch?") == "Das ist gut Ich komme Du auch", "!/./? sonrası yeni cümle büyür")
    check(G.format("Hallo\nich bin hier") == "Hallo\nIch bin hier", "satır sonu yeni cümle sayılır, boşluk korunur")
    check(G.format("Können Sie kommen?") == "Können Sie kommen", "Sie mid-cümle olduğu gibi kalır")
    check(G.format("  wie geht's?") == "  Wie gehts", "baştaki boşluk korunur, apostrof silinir")
    check(G.format("Über Größe, Äpfel und Übung.") == "Über größe äpfel und übung", "Umlaut ve ß harfleri korunur")
    check(G.format("") == "", "boş metin")
    check(G.format("...") == "", "yalnız noktalama")
}

// MARK: - Hazır yanıtlar (saf mantık + dosya)
section("Hazır yanıtlar: eşleştirici")
do {
    let merhaba = ReadyReply(label: "Karşılama", abbreviation: "/merhaba", content: "Merhaba, size nasıl yardımcı olabilirim?")
    let giris = ReadyReply(label: "Giriş", abbreviation: "sexchatgiriş", content: "Das Video startet")
    var m = ReplyMatcher(replies: [merhaba, giris])
    func typeAll(_ text: String, _ m: inout ReplyMatcher) -> [ReplyMatch] {
        text.compactMap { m.type(String($0)) }
    }
    var hits = typeAll("/merhaba", &m)
    check(hits.count == 1 && hits[0].replyID == merhaba.id && hits[0].deleteCount == 7 && hits[0].trailing == nil,
          "/merhaba son harfte tetiklenir, 7 karakter silinir")
    m.reset()
    hits = typeAll("sexchatgiriş", &m)
    check(hits.count == 1 && hits[0].replyID == giris.id && hits[0].deleteCount == 11, "Türkçe ş içeren kısayol eşleşir")
    m.reset()
    check(typeAll("Bugün /merhab", &m).isEmpty, "eksik kısayol tetiklenmez")
    m.reset()
    check(typeAll("abc/merhaba", &m).isEmpty, "harften hemen sonra (kelime içinde) tetiklenmez")
    m.reset()
    check(typeAll("tamam /merhaba", &m).count == 1, "boşluktan sonra tetiklenir")
    m.reset()
    _ = typeAll("/merhabx", &m); m.backspace()
    check(typeAll("a", &m).count == 1, "geri silme ile düzeltilen kısayol tetiklenir")
    m.reset()
    _ = typeAll("/merh", &m); m.reset()
    check(typeAll("aba", &m).isEmpty, "sıfırlama (tık/odak değişimi) yarım kısayolu unutturur")
    m.reset()
    check(typeAll("/MERHABA", &m).isEmpty, "büyük/küçük harfe duyarlı")

    let kisa = ReadyReply(label: "Kısa", abbreviation: "/kap", content: "KISA")
    let uzun = ReadyReply(label: "Uzun", abbreviation: "/kapat", content: "UZUN")
    var p = ReplyMatcher(replies: [kisa, uzun])
    hits = typeAll("/kapat", &p)
    check(hits.count == 1 && hits[0].replyID == uzun.id && hits[0].deleteCount == 5, "önek çakışmasında uzun kısayol hemen tetiklenir")
    p.reset()
    hits = typeAll("/kap ", &p)
    check(hits.count == 1 && hits[0].replyID == kisa.id && hits[0].deleteCount == 4 && hits[0].trailing == " ",
          "kısa kısayol boşlukla tetiklenir, boşluk geri yazılır")
    p.reset()
    check(typeAll("/kapx", &p).isEmpty, "kısa kısayoldan sonra harf gelirse tetiklenmez")
    var empty = ReplyMatcher(replies: [])
    check(empty.type("x") == nil && empty.isEmpty, "boş kitaplık hiçbir şey yapmaz")
}

section("Hazır yanıtlar: kitaplık ve eski kayıt aktarımı")
do {
    let legacyJSON = """
    {"version":2,"expansionCount":3,"macros":[],"settings":{},"groups":[
      {"id":"8E00A752-825A-445F-A4B8-963F7640CDF2","name":"Destek","enabled":true,"snippets":[
        {"id":"95C080BB-2E66-4A8C-90E9-48D755497D92","abbreviation":"/merhaba","label":"Karşılama","content":"Merhaba!","enabled":true,"caseSensitive":true,"createdAt":"2026-11-21T15:25:33Z","modifiedAt":"2026-11-21T15:25:57Z"},
        {"abbreviation":"/bos","label":"Boş","content":"","enabled":true}
      ]},
      {"name":"Kapalı grup","enabled":false,"snippets":[{"abbreviation":"/kapali","label":"K","content":"metin","enabled":true}]}
    ]}
    """
    let imported = ReadyReplyLibrary.importLegacy(data: Data(legacyJSON.utf8))
    check(imported.count == 2, "eski kitaplıktan 2 geçerli yanıt alındı (boş içerik atlandı)")
    check(imported.first?.id.uuidString == "95C080BB-2E66-4A8C-90E9-48D755497D92" && imported.first?.label == "Karşılama",
          "kimlik ve başlık korunur")
    check(imported.last?.enabled == false, "kapalı gruptaki yanıt kapalı gelir")
    check(ReadyReplyLibrary.importLegacy(data: Data("bozuk".utf8)).isEmpty, "OLUMSUZ: bozuk eski dosya boş liste")

    var library = ReadyReplyLibrary()
    check(library.merge(legacy: imported) == 2 && library.importedLegacy, "aktarım eklendi ve işaretlendi")
    check(library.merge(legacy: imported) == 0, "ikinci aktarım kopya üretmez")

    var duplicate = ReadyReply(label: "Kopya", abbreviation: "/merhaba", content: "x")
    check(library.issue(for: duplicate) == .duplicate("Karşılama"), "aynı kısayol reddedilir")
    duplicate.abbreviation = "/yeni kayit"
    check(library.issue(for: duplicate) == .whitespaceInAbbreviation, "boşluklu kısayol reddedilir")
    duplicate.abbreviation = "x"
    check(library.issue(for: duplicate) == .tooShort, "tek karakterlik kısayol reddedilir")
    check(library.activeReplies.count == 1, "etkin kısayol: yalnız açık ve geçerli olanlar")
    library.expansionEnabled = false
    check(library.activeReplies.isEmpty, "genel anahtar kapalıyken hiçbir kısayol etkin değil")

    let file = tmpRoot.appendingPathComponent("HazirYanitlar.json")
    try library.save(to: file)
    let reread = try ReadyReplyLibrary.load(from: file)
    check(reread == library, "kitaplık kaydedilip aynen geri okunur")
    check((try? ReadyReplyLibrary.load(from: tmpRoot.appendingPathComponent("yok.json")))?.replies.isEmpty == true,
          "dosya yoksa boş kitaplık")
    try Data("{bozuk".utf8).write(to: file)
    check((try? ReadyReplyLibrary.load(from: file)) == nil, "OLUMSUZ: bozuk dosya hata verir (üzerine yazılmaz)")
} catch { check(false, "kitaplık testi: \(error)") }

// MARK: - Arama kısayolu (saf karar mantığı)
section("arama kısayolu: ⌘ Boşluk / ⌃ Boşluk")
do {
    typealias H = LauncherHotkey
    let space = H.spaceKeyCode
    check(H.trigger(keyCode: space, flags: H.commandMask, frontmostBundleID: "com.apple.finder") == .command, "⌘ Boşluk açar")
    check(H.trigger(keyCode: space, flags: H.controlMask, frontmostBundleID: "com.apple.finder") == .control,
          "⌃ Boşluk açar (Logitech'te Control alışkanlığı)")
    check(H.trigger(keyCode: space, flags: H.controlMask, frontmostBundleID: "com.apple.Terminal") == nil,
          "terminalde ⌃ Boşluk uygulamaya bırakılır")
    check(H.trigger(keyCode: space, flags: H.commandMask, frontmostBundleID: "com.apple.Terminal") == .command,
          "terminalde de ⌘ Boşluk açar")
    check(H.trigger(keyCode: space, flags: H.commandMask | H.optionMask, frontmostBundleID: nil) == nil, "⌥⌘ Boşluk (Finder araması) dokunulmaz")
    check(H.trigger(keyCode: space, flags: H.commandMask | H.controlMask | H.optionMask, frontmostBundleID: nil) == nil,
          "⌃⌥⌘ Boşluk (Spotlight) dokunulmaz")
    check(H.trigger(keyCode: space, flags: H.commandMask | H.shiftMask, frontmostBundleID: nil) == nil, "⇧⌘ Boşluk tetiklemez")
    check(H.trigger(keyCode: space, flags: 0, frontmostBundleID: nil) == nil, "yalın Boşluk tetiklemez")
    check(H.trigger(keyCode: 9, flags: H.commandMask, frontmostBundleID: nil) == nil, "⌘V tetiklemez")
    check(H.trigger(keyCode: space, flags: H.commandMask | 0x0080_0000 | 0x0000_0100, frontmostBundleID: nil) == .command,
          "fn/cihaz bayrakları karışık gelse de ⌘ Boşluk tanınır")
    check(H.describe(flags: H.controlMask | H.commandMask) == "⌃⌘" && H.describe(flags: 0) == "yok", "günlük için değiştirici adı")
}

// MARK: - Payda: sohbetten satış taslağı (saf mantık)
section("Payda: numara, banka, fiyat, kategori, taslak")
do {
    check(PaydaPhone.normalize("+41 79 123 45 67") == "+41791234567", "numara Payda biçiminde (yalnız rakam ve +)")
    check(PaydaPhone.normalize("‎+90 (532) 111-22-33‬") == "+905321112233", "görünmez yön işaretleri ve parantez atılır")
    check(PaydaPhone.detect(in: "+41 79 123 45 67") == "+41791234567", "başlıktaki numara tanınır")
    check(PaydaPhone.detect(in: "Lara Müşteri") == nil && PaydaPhone.detect(in: "12:45") == nil, "isim/saat numara sayılmaz")
    check(PaydaPhone.canonical("+41 79 123 45 67") == "41791234567", "kart kimliği Payda canonPhone ile aynı (emülatörde doğrulandı)")
    check(PaydaPhone.canonical("+90 555 111 22 33") == "5551112233" && PaydaPhone.canonical("0555 111 22 33") == "5551112233",
          "Türk numarası son 10 hane")
    check(PaydaPhone.lookupCandidates("+41791234567") == ["41791234567", "0041791234567"], "0041… ayrı kart olabileceği için o da aranır")

    // Telegram kullanıcı adı: Payda tests/guvenlik.mjs "28b" ve Windows CoreTests ile aynı örnekler.
    for (raw, normalized, canonical) in [
        ("@AliVeli", "@AliVeli", "@aliveli"), (" @ali_veli99 ", "@ali_veli99", "@ali_veli99"), ("t.me/AliVeli", "@AliVeli", "@aliveli"),
        ("https://t.me/AliVeli?text=merhaba", "@AliVeli", "@aliveli"), ("https://telegram.me/AliVeli/", "@AliVeli", "@aliveli"),
        ("t.me/+41791234567", "+41791234567", "41791234567"), ("@abc", "", ""), ("@ali veli", "", ""), ("@../../users", "", ""),
        ("@9ali", "", ""), ("aliveli", "", "")] {
        check(PaydaPhone.normalize(raw) == normalized && PaydaPhone.canonical(raw) == canonical, "müşteri anahtarı “\(raw)” → “\(canonical)”")
    }
    check(PaydaPhone.normalizeTyped("AliVeli") == "@AliVeli" && PaydaPhone.normalizeTyped("+41 79 123 45 67") == "+41791234567", "elle yazılan çıplak ad kabul")
    check(PaydaPhone.normalizeTyped("ali veli").isEmpty && PaydaPhone.normalizeTyped("  ").isEmpty, "OLUMSUZ: boşluklu ad ve boş kutu müşteri değil")
    check(PaydaPhone.lookupCandidates("@AliVeli") == ["@aliveli"] && PaydaPhone.detect(in: "@AliVeli") == nil, "kullanıcı adı tek kartta aranır, numara sayılmaz")
    check(PaydaPhone.mask("@AliVeli") == "@…li" && PaydaPhone.mask("+41791234567") == "…4567", "maske: kullanıcı adının tamamı yazılmaz")
    for (url, username, peer) in [
        ("https://web.telegram.org/k/#@AliVeli", "@AliVeli", nil), ("https://web.telegram.org/k/#@ali_veli_99", "@ali_veli_99", nil),
        ("https://web.telegram.org/a/#123456789", nil, "123456789"), ("https://web.telegram.org/a/#-1001234567890_12", nil, "-1001234567890"),
        ("https://web.telegram.org/k/", nil, nil)] as [(String, String?, String?)] {
        check(TelegramWeb(url: url) == TelegramWeb(username: username, peerID: peer), "Telegram Web adresi: \(url)")
    }
    check(TelegramWeb(url: "https://web.telegram.org.example.com/k/#@AliVeli") == nil && TelegramWeb(url: "http://web.telegram.org/k/#@AliVeli") == nil
          && TelegramWeb(url: "https://web.whatsapp.com/") == nil && TelegramWeb(url: nil) == nil, "OLUMSUZ: başka site Telegram sayılmaz")
    check(TelegramWeb.username(label: "Username", value: "@AliVeli") == "@AliVeli" && TelegramWeb.username(label: "Kullanıcı Adı", value: "AliVeli") == "@AliVeli",
          "profil satırından kullanıcı adı")
    check(TelegramWeb.username(label: "Bio", value: "@AliVeli") == nil, "OLUMSUZ: başka satırdaki @ad alınmaz")
    let idKey = "@tg__4242"
    check(TelegramID.key("4242") == idKey && [nil, "", "-4242", "777000", "12", "42x42"].allSatisfy { TelegramID.key($0) == nil }, "Telegram kimliği: yalnız kişi")
    check(TelegramID.peer(of: idKey) == "4242" && [nil, "@Ali_Veli", "+41791234567", "@tg__", "@tg__ali"].allSatisfy { TelegramID.peer(of: $0) == nil },
          "Telegram kimliği: gerçek ad ve numara kimlik sayılmaz")
    check(TelegramID.display(idKey) == "Telegram #4242" && TelegramID.display("@Ali_Veli") == "@Ali_Veli", "Telegram kimliği: ekrandaki yazım")
    check([PaydaPhone.normalize(idKey), PaydaPhone.normalizeTyped(idKey), PaydaPhone.canonical(idKey)].allSatisfy { $0 == idKey },
          "Telegram kimliği: Payda anahtarı olduğu gibi kalır")
    check(ChatMemory.learn(known: idKey, value: "+41791234567", unique: true, typed: true) == "+41791234567"
          && ChatMemory.resolve(known: "+41791234567", read: idKey).value == "+41791234567"
          && ChatMemory.learn(known: idKey, value: "@Ali_Veli", unique: true, typed: false) == "@Ali_Veli", "Telegram kimliği: elle yazılan numara kimliğin yerine geçer")
    check(TelegramWeb.isK("https://web.telegram.org/k/#4242") && !TelegramWeb.isK("https://web.telegram.org/a/#4242") && !TelegramWeb.isK(nil), "Telegram Web sürümü")
    func mark(_ url: String, _ classes: String) -> TelegramListMark? { TelegramListMark(url: url, classes: classes.components(separatedBy: " ")) }
    let named = mark("https://web.telegram.org/k/#4242", "row chatlist-chat gozcu-tg-4242-@Ali_Veli active")
    check(named?.username == "@Ali_Veli" && named?.checked == true && named?.peerID == "4242", "liste satırındaki kullanıcı adı okunur")
    let nameless = mark("https://web.telegram.org/k/#4242", "row gozcu-tg-4242-yok")
    check(nameless?.username == nil && nameless?.checked == true, "kullanıcı adı olmayan kişi bilinir")
    check(nameless?.key == "@tg__4242" && named?.key == "@Ali_Veli", "liste: kullanıcı adı olmayan kişi Telegram kimliğiyle aranır")
    let stale = mark("https://web.telegram.org/k/#4242", "row gozcu-tg-777-@baska_kisi")
    check(stale?.username == nil && stale?.checked == false && stale?.key == nil, "OLUMSUZ: satır başka kişiye geçtiyse eski ad alınmaz")
    check(mark("https://web.telegram.org/k/#-4242", "row") == nil && mark("https://web.telegram.org/k/#777000", "row") == nil
          && mark("https://web.whatsapp.com/#4242", "row") == nil && mark("https://web.telegram.org/k/", "row") == nil, "OLUMSUZ: grup, Telegram'ın kendisi ve başka bağlantı kişi değil")
    check(TelegramListMark.clock("9:12 PM") == "9:12" && TelegramListMark.clock("14:02") == "14:02" && TelegramListMark.clock("Pzt") == nil
          && TelegramListMark.clock("14:02 oke") == nil, "liste satırının saati (12 ve 24 saat)")
    typealias P = ChatListPerson
    check(P.resolve(read: "@anna", known: nil, checked: true) == .key("@anna") && P.resolve(read: nil, known: "@anna", checked: false) == .key("@anna"), "liste: ad ya da hatırlanan anahtar")
    check(P.resolve(read: "@anna", known: "+41791234567", checked: true) == .key("+41791234567"), "liste: elle yazılan numara kartla aynı kalır")
    check(P.resolve(read: nil, known: nil, checked: true) == .unsaved && P.resolve(read: nil, known: "", checked: false) == .unknown, "liste: kullanıcı adı yok → Yeni; bilinmiyor → etiket yok")
    check(P.uniqueNames(["Anna", "Mia", "Anna", ""]) == ["Mia"], "liste: iki kez geçen ad kimseye bağlanmaz")
    check(P.desktopRowName("Anna Müller, Premium, 3 okunmamış mesaj, Merhaba") == "Anna Müller" && P.desktopRowName("Mia") == "Mia", "Telegram uygulaması satırından ad")
    check(TelegramWeb.sameProfileRow(label: CGRect(x: 1000, y: 322, width: 60, height: 18), name: CGRect(x: 1000, y: 300, width: 80, height: 20)), "etiketin hemen üstündeki ad aynı satır")
    check(!TelegramWeb.sameProfileRow(label: CGRect(x: 1000, y: 322, width: 60, height: 18), name: CGRect(x: 700, y: 320, width: 80, height: 20)), "OLUMSUZ: mesajdaki @ad başka hizada")
    check(TelegramSupport.accepted("Hangi hesap? zorunlu.") && TelegramSupport.refused("Geçerli numara girin.") && !TelegramSupport.accepted("Geçerli numara girin."),
          "yeni/eski Payda cevabı ayırt edilir")
    check(TelegramSupport.carriesUsername(["phone": "@mia99"]) && TelegramSupport.carriesUsername(["data": ["customerPhone": "@mia99"]])
          && !TelegramSupport.carriesUsername(["phone": "41791234567"]) && !TelegramSupport.carriesUsername(["pid": "p"]), "yalnız kullanıcı adlı kayıtta sorulur")
    typealias M = ChatMemory
    check(M.resolve(known: "@anna", read: nil) == ("@anna", true) && M.resolve(known: "", read: nil) == (nil, false), "hatırlanan ad; belirsiz ad hatırlanmaz")
    check(M.resolve(known: "+41791234567", read: "@anna") == ("+41791234567", true), "numarayla kayıtlı kişinin kartı profil açılınca değişmez")
    check(M.resolve(known: "@eski", read: "@yeni") == ("@yeni", false), "sohbette okunan kullanıcı adı hatırlanandan üstün")
    check(M.learn(known: "@anna_one", value: "@anna_two", unique: false, typed: true) == "", "aynı görünen adlı ikinci kişi → ad kimseye bağlanmaz")
    check(M.learn(known: "", value: "@anna", unique: false, typed: true) == "" && M.learn(known: nil, value: "@anna", unique: false, typed: true) == "@anna", "belirsiz ad belirsiz kalır")
    check(M.learn(known: "@yanlis", value: "@dogru", unique: true, typed: true) == "@dogru", "kişi kimliğinde düzeltme geçer")
    check(M.learn(known: "+41791234567", value: "@anna", unique: true, typed: false) == "+41791234567", "profilden okunan ad yazılmış numarayı ezmez")

    check(PaydaPhone.detect(in: ChatHeader.subject("\u{200E}+41 79 123 45 67\u{200E}, çevrimiçi")) == "+41791234567",
          "WhatsApp başlığı “+41 79 …, çevrimiçi” → numara")
    check(ChatHeader.subject("Ayşe Yılmaz\u{200E}, son görülme bugün 14:02") == "Ayşe Yılmaz", "kayıtlı kişi başlığı → ad (durum atılır)")
    let banks = ["Ziraat", "Akbank", "İş Bankası"]
    check(BankDetector.lastBank(in: "schick mir auf ziraat bitte", banks: banks) == "Ziraat", "küçük harfle yazılan banka bulunur")
    check(BankDetector.lastBank(in: "önce Akbank dedim sonra ZİRAAT", banks: banks) == "Ziraat", "birden çoksa en son yazılan")
    check(BankDetector.lastBank(in: "is bankasi hesabı", banks: banks) == "İş Bankası", "Türkçe karakter/aksan duyarsız")
    check(BankDetector.lastBank(in: "akbankasi değil", banks: banks) == nil, "kelime içinde geçen banka sayılmaz")

    check(PriceDetector.lastPrice(in: "das kostet 55.-") == DetectedPrice(amount: 55, currency: "CHF", evidence: "55.-"), "55.- → 55 CHF")
    check(PriceDetector.lastPrice(in: "önce 50 € sonra 70 CHF")?.amount == 70, "birden çok fiyatta en sonuncusu")
    check(PriceDetector.lastPrice(in: "₺1.250 olur")?.amount == 1250 && PriceDetector.lastPrice(in: "₺1.250 olur")?.currency == "TL", "₺1.250 → 1250 TL (Payda kodu)")
    check(PriceDetector.lastPrice(in: "12,50 eur")?.amount == 12.5, "virgüllü ondalık")
    check(PriceDetector.lastPrice(in: "6 videos und 10 bilder") == nil, "para birimi olmayan sayı fiyat değil")

    let list = "6 videos und 10 bilder 50.- \n12 videos und 25 bilder 70.-\nSexchat mit bilder und videos 30 min 55.-\nSexchat 60min 85.-"
    let cats = ["Sohbet", "Video", "Resim"]
    check(CategoryGuesser.guess(price: DetectedPrice(amount: 70, currency: "CHF", evidence: "70.-"), priceList: list, categories: cats) == "Video", "70.- satırı → Video")
    check(CategoryGuesser.guess(price: DetectedPrice(amount: 85, currency: "CHF", evidence: "85.-"), priceList: list, categories: cats) == "Sohbet", "Sexchat satırı → Sohbet")
    check(CategoryGuesser.guess(price: DetectedPrice(amount: 999, currency: "CHF", evidence: "999.-"), priceList: list, categories: cats) == nil, "listede olmayan fiyat → tahmin yok")

    var tracker = ChatContextTracker()
    let chat = "+41791234567"
    tracker.record(reply: "Fiyat", content: list, conversation: chat)
    tracker.record(typed: "ok dann 70.- auf Akbank", conversation: chat)
    tracker.record(typed: "x", conversation: "+4100000000")
    check(tracker.context(for: chat)?.typedTail.hasSuffix("auf Akbank") == true, "yazılanlar sohbete göre ayrı tutulur")

    let project = PaydaProjectConfig(id: "p1", name: "Test", accounts: ["Lara", "Mia"], banks: ["Ziraat", "Akbank"],
                                     saleCategories: cats, tones: ["Samimi", "Resmi"], priceListTitles: ["Fiyat"])
    let draft = SaleDraftBuilder.build(phone: chat, context: tracker.context(for: chat), project: project, mappedAccount: "Mia", lastTone: "Resmi")
    check(draft.phone?.value == chat && draft.account?.value == "Mia", "numara ve eşlenmiş hesap dolar")
    check(draft.bank?.value == "Akbank" && draft.bank?.source.contains("Akbank") == true, "banka yazdığından algılanır, kaynağı gösterilir")
    check(draft.amount?.value == "70" && draft.currency?.value == "CHF", "tutar ve para birimi son fiyattan")
    check(draft.priceList.value == "Fiyat" && draft.category?.value == "Video", "fiyat listesi gösterildi + kategori tahmini")
    check(draft.tone?.value == "Resmi" && draft.missing(for: project).isEmpty, "üslup hatırlanır; eksik alan yok")

    let empty = SaleDraftBuilder.build(phone: nil, context: nil, project: project, mappedAccount: "Yok", lastTone: nil)
    check(empty.priceList.value == PaydaProjectConfig.notShown, "liste kullanılmadıysa “Göstermedim”")
    check(Set(empty.missing(for: project)) == ["Hesap", "Banka", "Tutar", "Kategori"], "OLUMSUZ: tanımsız hesap eşlenmez, eksikler işaretlenir")
    tracker.clear(chat)
    check(tracker.context(for: chat) == nil, "kayıttan sonra sohbet ipuçları silinir")
    check(PaydaRequest.code(forCategory: "Video") == "video" && PaydaRequest.code(forCategory: "Resim") == "foto"
          && PaydaRequest.code(forCategory: "Sohbet") == "sohbet", "kategori → Payda talep kodu")
    check(PaydaRequest.label("ozel-icerik") == "özel içerik" && PaydaRequest.options.count == 12, "Payda talep listesi (12 seçenek)")
    check(PaydaAccountMatch.match("Lara", accounts: ["Lara", "Mia"]) == "Lara", "Ferdium servis adı = Payda hesabı")
    check(PaydaAccountMatch.match("lara wp", accounts: ["Lara", "Mia"]) == "Lara", "servis adı hesabı içeriyor → eşleşir")
    check(PaydaAccountMatch.match("Mi", accounts: ["Mia", "Mira"]) == nil, "OLUMSUZ: belirsiz/kısa ad eşlenmez")
    check(PaydaAccountMatch.match("Zoe", accounts: ["Lara", "Mia"]) == nil, "OLUMSUZ: tanımsız ad eşlenmez")
    let mine = ["Sexchat", "Fotoğraf", "Video", "Dominachat", "Dickrating", "Bahşiş"]
    let mineList = "Sexchat 30min 55.-\nDominachat 30min 60.-\n20 Fotos 40.-\n5 videos 45.-\nDickrating 25.-\nTrinkgeld 10.-"
    check(CategoryGuesser.guess(line: "Sexchat 30min 55.-", categories: mine) == "Sexchat", "Sexchat satırı → Sexchat")
    check(CategoryGuesser.guess(line: "Dominachat 30min 60.-", categories: mine) == "Dominachat", "Dominachat satırında “chat” değil Domina")
    check(CategoryGuesser.guess(line: "20 bilder 40.-", categories: mine) == "Fotoğraf", "bilder → Fotoğraf")
    check(CategoryGuesser.guess(line: "Dick rating 25.-", categories: mine) == "Dickrating", "Dick rating → Dickrating")
    check(CategoryGuesser.guess(line: "Trinkgeld 10.-", categories: mine) == "Bahşiş", "Trinkgeld → Bahşiş")
    check(CategoryGuesser.guess(price: DetectedPrice(amount: 45, currency: "CHF", evidence: "45.-"), priceList: mineList, categories: mine) == "Video",
          "fiyat listesinde 45.- satırı → Video")
    // Payda aynası (sahip 2026-12-07): seçenekler yalnız Payda'nın "Tür" listesinden; alan/almayan ayrı yerde.
    let payda = ["Sexchat", "Kamera", "Fotograf", "Buluşma", "Tek kullanımlık", " sexchat ", "Bahşiş"]
    let sale = PaydaCategories.saleOptions(paydaCategories: payda)
    check(sale == ["Sexchat", "Fotograf", "Tek kullanımlık", "Bahşiş"],
          "Aldı: Payda'nın türleri Payda sırasıyla, tekrar bir kez, cam/buluşma (satış olamaz) yok")
    check(!sale.contains("Video") && !sale.contains("Dickrating"), "OLUMSUZ: Payda'da olmayan tür (Video, Dickrating) satışta çıkmaz")
    let touch = PaydaCategories.touchOptions(paydaCategories: payda)
    check(touch.map(\.label) == ["Kamera", "Buluşma", "Sexchat", "Fotograf", "Tek kullanımlık", "Bahşiş"],
          "Almadı: önce cam/buluşma talepleri, sonra kalan Payda türleri")
    check(touch.map(\.code) == ["goruntulu", "bulusma", "sohbet", "foto", "", ""], "Payda türü → talep kodu (Kamera → görüntülü, Sexchat → sohbet)")
    check(touch.allSatisfy { payda.contains($0.id) }, "görüşme seçeneği Payda türünün kendisi (uydurma seçenek yok)")
    let noCats = PaydaCategories.touchOptions(paydaCategories: [])
    check(noCats.count == 12 && noCats.first?.id == "kod:foto" && PaydaCategories.saleOptions(paydaCategories: []).isEmpty,
          "Payda'da tür yoksa görüşmede Payda'nın 12 talep türü (Payda web gibi), satışta tür yok")
    check(PaydaCategories.saleOptions(paydaCategories: ["Kamera"]) == ["Kamera"], "yalnız cam türü varsa satış yine de girilebilir")
    check(PaydaCategories.quickWant(code: "goruntulu") == "cam istiyor · dümdüz konuşuldu"
          && PaydaCategories.quickWant(code: "bulusma") == "buluşma istiyor",
          "karttaki tek dokunuşlar Payda web'deki aynı düğmelerin metnini yazar")
    check(PaydaProjectConfig.defaultSaleCategories == ["Sohbet", "Video", "Resim"] && PaydaProjectConfig.defaultTones == ["Samimi", "Resmi", "Arkadaşça"],
          "alan hiç yoksa Payda'nın varsayılanları (sunucu VARSAYILAN_SALE_CATS / VARSAYILAN_TONES)")
    // Payda'daki yenilik düğmesiz gelir ve ne değiştiği yazılır (sahip 2026-12-25)
    func cfg(_ accounts: [String], _ banks: [String]) -> PaydaProjectConfig {
        PaydaProjectConfig(id: "p", name: "Demo", accounts: accounts, banks: banks, saleCategories: ["Video"], tones: ["Samimi"], priceListTitles: [])
    }
    check(PaydaChanges.message(PaydaChanges.describe(cfg(["Lara"], ["Ziraat", "Akbank"]), cfg(["Lara", "Shirin"], ["Ziraat"])))
          == "Payda’dan geldi: yeni hesap Shirin · silinen banka Akbank", "yeni hesap ve silinen banka adıyla yazılır")
    check(PaydaChanges.message(PaydaChanges.describe(cfg(["Lara", "Mia"], []), cfg(["Mia", "Lara"], []))) == nil, "OLUMSUZ: yalnız sıra değişince haber yok")
    let oldNotes = [PaydaSnippet(category: "Bankalar", title: "Ziraat IBAN", body: "TR00"), PaydaSnippet(category: "Fiyat", title: "Liste", body: "50.-")]
    let newNotes = [PaydaSnippet(category: "Bankalar", title: "Ziraat IBAN", body: "TR11"), PaydaSnippet(category: "Bankalar", title: "Papara", body: "123")]
    check(PaydaChanges.describe(oldNotes, newNotes) == ["yeni hazır not Papara", "silinen hazır not Liste", "güncellenen hazır not Ziraat IBAN"],
          "IBAN'ı değişen not “güncellenen” yazılır, yeni/silinen ayrı")
    check(PaydaChanges.describe(oldNotes, oldNotes).isEmpty, "OLUMSUZ: aynı notlar haber üretmez")
    let anchor = Date(timeIntervalSince1970: 1_000_000)
    check(PaydaChanges.isDue(last: anchor, now: anchor + 18, inUse: true) && !PaydaChanges.isDue(last: anchor, now: anchor + 14, inUse: true)
          && !PaydaChanges.isDue(last: anchor, now: anchor + 100, inUse: false) && PaydaChanges.isDue(last: anchor, now: anchor + 118, inUse: false),
          "sohbet açıkken 20 sn, boştayken 2 dk")
    typealias L = PaydaListStatus
    let refusedTouch = PaydaRisk.Touch(account: "Lara", outcome: "refused", want: "Cam istiyor", atMs: 1)
    check(L.classify(exists: false, count: 0, purchaseCount: 0, touches: [], blocked: false, threshold: 4) == .new, "Payda'da kaydı yok → Yeni")
    check(L.classify(exists: true, count: 3, purchaseCount: 3, touches: [refusedTouch], blocked: false, threshold: 4) == .customer(purchases: 3), "alımı var → Müşteri · 3")
    check(L.classify(exists: true, count: 0, purchaseCount: 0, touches: [refusedTouch], blocked: false, threshold: 4) == .timeWaster(accounts: 1), "yazıldı almadı → Boş yapıyor")
    check(L.classify(exists: true, count: 0, purchaseCount: 0, touches: [refusedTouch], blocked: false, threshold: 1) == .blockSuggested(accounts: 1), "eşik dolunca → ENGELLE")
    check(L.classify(exists: true, count: 5, purchaseCount: 5, touches: [], blocked: true, threshold: 4) == .blocked, "engelli her şeyden önce")
    check(L.classify(exists: true, count: 5, purchaseCount: 5, touches: [], blocked: true, fraud: true, threshold: 4) == .fraud,
          "dolandırıcı, engelli ve müşteri durumunun da önünde")
    check(L.fraud.label == "DOLANDIRICI", "listede DOLANDIRICI yazar")
    // Dolandırıcı notla da taşınır (eski Payda `fraud` alanını yazmaz)
    check(PaydaFraud.note("sahte dekont") == "DOLANDIRICI · sahte dekont" && PaydaFraud.note("  ") == "DOLANDIRICI",
          "giden not DOLANDIRICI ile başlar; boş not yalnız işaret")
    check(PaydaFraud.note("Dolandırıcı · para gelmedi") == "Dolandırıcı · para gelmedi", "işaret iki kez eklenmez")
    check(PaydaFraud.isFraud(flag: false, blocked: true, note: "DOLANDIRICI · sahte dekont"), "eski Payda: engel + işaretli not → dolandırıcı")
    check(PaydaFraud.isFraud(flag: false, blocked: true, note: "dolandırıcı"), "küçük harf/Türkçe ı da tanınır")
    check(!PaydaFraud.isFraud(flag: false, blocked: false, note: "DOLANDIRICI"), "engel kalkınca işaretli not dolandırıcı saymaz")
    check(!PaydaFraud.isFraud(flag: false, blocked: true, note: "spam atıyor"), "düz engel dolandırıcı değil")
    check(PaydaFraud.isFraud(flag: true, blocked: true, note: ""), "yeni Payda: fraud alanı yeter")
    check(PaydaFraud.displayNote("DOLANDIRICI · sahte dekont") == "sahte dekont" && PaydaFraud.displayNote("DOLANDIRICI") == ""
          && PaydaFraud.displayNote("spam") == "spam", "kartta işaret tekrar yazılmaz")
    // Kart yeri: köşeye bağlı, büyüyünce köşe yerinde kalır, sürükle-bırak hatırlanır
    let std = CardPlacement.standard
    let o1 = std.origin(cardWidth: 290, cardHeight: 200, areaWidth: 1920, areaHeight: 1050)
    check(o1.x == 1920 - 290 - 12 && o1.y == 12, "varsayılan: sağ üst köşe, 12 pay")
    let o2 = std.origin(cardWidth: 290, cardHeight: 600, areaWidth: 1920, areaHeight: 1050)
    check(o2.x == o1.x && o2.y == o1.y, "üst köşede kart büyüyünce yeri değişmez (aşağı uzar)")
    let bottomRight = CardPlacement(corner: .bottomRight, dx: 12, dy: 12, screen: nil)
    let small = bottomRight.origin(cardWidth: 290, cardHeight: 200, areaWidth: 1920, areaHeight: 1050)
    let tall = bottomRight.origin(cardWidth: 290, cardHeight: 500, areaWidth: 1920, areaHeight: 1050)
    check(small.y + 200 == tall.y + 500 && small.y + 200 == 1050 - 12, "alt köşede kart yukarı uzar, alt kenar sabit")
    let huge = std.origin(cardWidth: 290, cardHeight: 2000, areaWidth: 1920, areaHeight: 1050)
    check(huge.y == 0, "kart ekrandan uzunsa üstü görünür kalır")
    let lost = CardPlacement(corner: .topLeft, dx: 3000, dy: 3000, screen: nil).origin(cardWidth: 290, cardHeight: 200, areaWidth: 1366, areaHeight: 728)
    check(lost.x == 1366 - 290 && lost.y == 728 - 200, "küçük ekranda kart ekran dışına çıkmaz")
    let dropCorner = CardPlacement.dropped(left: 1600, top: 900, right: 20, bottom: 30, screen: "B")
    check(dropCorner == CardPlacement(corner: .bottomRight, dx: 12, dy: 12, screen: "B"), "köşeye yakın bırakılınca köşeye oturur")
    let dropFree = CardPlacement.dropped(left: 300.4, top: 210.6, right: 1300, bottom: 600, screen: nil)
    check(dropFree == CardPlacement(corner: .topLeft, dx: 300, dy: 211, screen: nil), "ortaya bırakılınca tam orada kalır (en yakın köşeye bağlı)")
    check(CardPlacement.dropped(left: -40, top: 500, right: 1700, bottom: 300, screen: nil).dx == 12, "ekran dışına taşan kart kenara oturur")
    let encoded = try? JSONEncoder().encode(dropFree)
    check(encoded.flatMap { try? JSONDecoder().decode(CardPlacement.self, from: $0) } == dropFree, "kart yeri kaydedilip geri okunur")
    // Ses: Payda'daki duygu etiketleri (Türkçe görünür, İngilizce gider)
    check(PaydaVoiceTags.translate("[heyecanlı] Hallo [ güler ] du [Fısıldar]") == "[excited] Hallo [laughing] du [whispering]",
          "Türkçe duygu etiketleri İngilizceye çevrilir (boşluk/büyük harf fark etmez)")
    check(PaydaVoiceTags.translate("[bilinmeyen] selam [1]") == "[bilinmeyen] selam [1]", "bilinmeyen etiket olduğu gibi kalır")
    check(PaydaVoiceTags.groups().map(\.title) == ["Duygu", "Sesler", "Söyleyiş"] && PaydaVoiceTags.groups().flatMap(\.tags).count == 32,
          "üç grup, 32 etiket (Payda ile aynı)")
    check(PaydaVoiceTags.groups(matching: "nefes").flatMap(\.tags) == ["nefes nefese", "şaşırıp nefes alır", "sert nefes verir"],
          "duygu araması")
    check(PaydaVoiceTags.append("güler", to: "selam") == "selam [güler] " && PaydaVoiceTags.append("güler", to: "") == "[güler] ",
          "etiket metne boşlukla eklenir")
    // Cam istiyor = hiçbir şey gösterilmedi
    check(PaydaCategories.meansNothingShown(code: touch[0].code) && PaydaCategories.meansNothingShown(code: touch[1].code)
          && touch[1].code == "bulusma" && !PaydaCategories.meansNothingShown(code: touch[2].code)
          && !PaydaCategories.meansNothingShown(code: ""), "Cam istiyor ve Buluşma → hiçbir şey gösterilmedi; Tek kullanımlık/Belirtmedi değil")
    // Geçmiş: hangi hesap, hangi banka (alım + görüşme, en yeni üstte)
    let history = PaydaHistory.lines(
        purchases: [PaydaHistory.Purchase(atMs: 3_000, account: "Mia", bank: "Ziraat", amount: 120, currency: "CHF"),
                    PaydaHistory.Purchase(atMs: 1_000, account: "", bank: "", amount: 49.5, currency: "TL")],
        touches: [PaydaRisk.Touch(account: "Lara", outcome: "refused", want: "Cam istiyor", atMs: 2_000, bankSeen: true, bank: "Akbank"),
                  PaydaRisk.Touch(account: "Lara", outcome: "nofollow", want: "Belirtmedi", atMs: 4_000)],
        limit: 3)
    check(history.map(\.atMs) == [4_000, 3_000, 2_000], "geçmiş en yeni üstte, sınır 3")
    check(history[1].kind == .purchase && history[1].account == "Mia" && history[1].bankText == "Ziraat" && history[1].detail == "120 CHF",
          "alım satırı: hesap Mia · banka Ziraat · 120 CHF")
    check(history[2].bankText == "Akbank" && history[2].detail == "Almadı · Cam istiyor", "görüşmede gördüğü banka + sonuç + ne istediği")
    check(history[0].bankText == "banka görmedi" && history[0].detail == "Dönmedi", "banka görmediyse açıkça yazar; Belirtmedi gizlenir")
    let oldest = PaydaHistory.lines(purchases: [PaydaHistory.Purchase(atMs: 1, account: "", bank: "", amount: 49.5, currency: "TL")], touches: [])
    check(oldest.first?.account == PaydaRisk.noAccount && oldest.first?.bankText == "banka yazılmamış" && oldest.first?.detail == "49.50 TL",
          "eski alımda hesap/banka yoksa uydurmaz")
    let todayMs = Date().timeIntervalSince1970 * 1000
    check(L.needsEntry(rowTime: "14:02", lastRecordMs: nil), "bugün yazışılmış, kayıt yok → Doldurulmadı")
    check(!L.needsEntry(rowTime: "14:02", lastRecordMs: todayMs), "bugün kaydı var → işaret yok")
    check(L.needsEntry(rowTime: "9.15", lastRecordMs: todayMs - 2 * 86_400_000), "kaydı eski → Doldurulmadı")
    check(!L.needsEntry(rowTime: "dün", lastRecordMs: nil) && !L.needsEntry(rowTime: "28.11.2026", lastRecordMs: nil), "bugün yazışılmamış → işaret yok")
    typealias T = PaydaRisk.Touch
    let fourAccounts = ["A", "B", "C", "D"].enumerated().map { T(account: $1, outcome: "refused", want: "video \($0)", atMs: Double($0)) }
    check(PaydaRisk.evaluate(count: 0, purchaseCount: 0, touches: fourAccounts, threshold: 4).warn, "4 farklı hesapta almadı → ENGELLE önerisi")
    check(PaydaRisk.evaluate(count: 0, purchaseCount: 0, touches: fourAccounts, threshold: 4).reason == "video 3", "neden = en son görüşmenin isteği")
    check(!PaydaRisk.evaluate(count: 1, purchaseCount: 0, touches: fourAccounts, threshold: 4).warn, "alımı olan müşteri uyarılmaz")
    check(!PaydaRisk.evaluate(count: 0, purchaseCount: 0, touches: fourAccounts, threshold: 0).warn, "eşik 0 = kapalı")
    let withBought = fourAccounts + [T(account: "D", outcome: "bought", want: "", atMs: 9)]
    check(!PaydaRisk.evaluate(count: 0, purchaseCount: 0, touches: withBought, threshold: 4).warn, "“aldı” görüşmesinin hesabı listeden düşer")
    let blanks = (0..<5).map { T(account: "", outcome: "refused", want: "", atMs: Double($0)) }
    check(PaydaRisk.evaluate(count: 0, purchaseCount: 0, touches: blanks, threshold: 2).accounts == ["Hesapsız"], "hesapsız görüşmeler tek kova")
    var old = ChatContextTracker()
    old.record(typed: "55.-", conversation: "a", now: Date(timeIntervalSinceNow: -7 * 3600))
    old.purge()
    check(old.contexts.isEmpty, "6 saatten eski ipuçları atılır")
}

section("Payda: hazır metinler, hatırlatma, doldurulmadı sayacı, ses seçimi")
do {
    let snippets = [PaydaSnippet(category: "Bankalar", title: "Ziraat IBAN", body: "Ziraat Bankası · TR00 …"),
                    PaydaSnippet(category: "Bankalar", title: "Akbank IBAN", body: "Akbank · TR11 …"),
                    PaydaSnippet(category: "Fiyatlar", title: "Fiyat listesi 2026", body: "6 videos 50.-"),
                    PaydaSnippet(category: "Genel", title: "Selam", body: "Hallo Schatz")]
    let banks = ["Ziraat", "Akbank"]
    check(PaydaSnippetMatcher.suggestions(snippets, typed: "über akbank bitte", banks: banks).map(\.title) == ["Akbank IBAN"],
          "sohbette Akbank yazıldı → Akbank IBAN önerilir")
    check(PaydaSnippetMatcher.suggestions(snippets, typed: "ziraat oder akbank? dann ZIRAAT", banks: banks).first?.title == "Ziraat IBAN",
          "iki banka geçerse en son yazılan öne çıkar")
    check(PaydaSnippetMatcher.suggestions(snippets, typed: "hier meine preise", banks: banks).map(\.title) == ["Fiyat listesi 2026"],
          "fiyat sorulunca fiyat listesi önerilir")
    check(PaydaSnippetMatcher.suggestions(snippets, typed: "wie geht es dir", banks: banks).isEmpty, "ilgisiz yazıda öneri yok")
    check(ReadyReplyShortcut.suggest(for: "Ziraat IBAN", existing: []) == "/ziraat", "kısayol önerisi: ilk kelime")

    // Payda'da değişen metin kısayolda da yenilenir; kullanıcının kendi düzenlemesi ezilmez.
    func bank(_ body: String, _ title: String = "Almancı Revolut") -> [PaydaSnippet] { [PaydaSnippet(category: "Banka Bilgileri", title: title, body: body)] }
    var synced = ReadyReplyLibrary(replies: [ReadyReply(label: "Almancı Revolut", abbreviation: "/alm", content: "eski IBAN"),
                                             ReadyReply(label: "Almancı Revolut", abbreviation: "/kendi", content: "kendi metnim")])
    check(synced.syncWithPayda(bank("eski IBAN")).isEmpty && synced.replies[0].paydaTitle == "Almancı Revolut", "aynı metin Payda'ya bağlanır")
    check(synced.syncWithPayda(bank("yeni IBAN")).count == 1 && synced.replies[0].content == "yeni IBAN" && synced.replies[0].abbreviation == "/alm", "Payda'da değişen metin kısayolda yenilendi")
    _ = synced.syncWithPayda(bank("yeni IBAN", "Revolut"))
    check(synced.syncWithPayda(bank("üçüncü IBAN", "Revolut")).count == 1 && synced.replies[0].label == "Revolut", "başlık değişse de izlenir")
    check(synced.syncWithPayda([]).isEmpty && synced.replies[0].content == "üçüncü IBAN", "OLUMSUZ: boş liste yanıtı silmez")
    synced.replies[0].content = "üçüncü IBAN + notum"
    check(synced.syncWithPayda(bank("dördüncü", "Revolut")).isEmpty && synced.replies[0].content == "üçüncü IBAN + notum", "OLUMSUZ: kullanıcının düzenlemesi ezilmez")
    check(synced.replies[1].content == "kendi metnim" && synced.replies[1].paydaTitle == nil, "OLUMSUZ: yalnız başlığı benzeyen yanıta dokunulmaz")
    let oldReply = #"{"id":"6F0C6D0E-2D7B-4C39-9F62-0F6A0C1B2D3E","label":"a","abbreviation":"/a","content":"b","enabled":true,"useCount":0,"createdAt":0,"modifiedAt":0}"#
    check((try? JSONDecoder().decode(ReadyReply.self, from: Data(oldReply.utf8)))?.paydaBody == nil, "eski yanıt dosyası okunur")
    check(ReadyReplyShortcut.suggest(for: "Ziraat IBAN", existing: ["/ziraat"]) == "/ziraatiban", "çakışırsa iki kelime")
    check(ReadyReplyShortcut.suggest(for: "Ziraat IBAN", existing: ["/ziraat", "/ziraatiban"]) == "/ziraat2", "o da doluysa numara")
    check(ReadyReplyShortcut.suggest(for: "Şükran İş Bankası", existing: []) == "/sukran", "Türkçe harfler sadeleşir")
    check(ReadyReplyShortcut.suggest(for: "  ", existing: []) == "/metin", "başlıksız metne yedek kısayol")

    let now = Date(timeIntervalSince1970: 1_800_000_000)
    let r1 = PaydaReminder(id: "a", note: "tekrar yaz", dueAtMs: (now.timeIntervalSince1970 - 60) * 1000, phone: "+41791234567", account: "Lara", done: false)
    let r2 = PaydaReminder(id: "b", note: "sonra", dueAtMs: (now.timeIntervalSince1970 + 3600) * 1000, phone: "", account: "", done: false)
    let r3 = PaydaReminder(id: "c", note: "kapalı", dueAtMs: 1, phone: "", account: "", done: true)
    check(ReminderSchedule.due([r2, r1, r3], now: now, notified: []).map(\.id) == ["a"], "yalnız vakti gelmiş açık hatırlatma bildirilir")
    check(ReminderSchedule.due([r1], now: now, notified: ["a"]).isEmpty, "bir kez bildirilen tekrar bildirilmez")
    check(r1.belongs(to: "+41 79 123 45 67") && !r2.belongs(to: "+41 79 123 45 67"), "hatırlatma numarası sohbetle kanonik eşleşir")
    check(ReminderPreset.oneHour.due(from: now) == now.addingTimeInterval(3600), "1 saat ön ayarı")

    var calendar = Calendar(identifier: .gregorian)
    calendar.timeZone = TimeZone(identifier: "Europe/Istanbul")!
    let morning = calendar.date(from: DateComponents(year: 2026, month: 12, day: 1, hour: 10))!
    let night = calendar.date(from: DateComponents(year: 2026, month: 12, day: 1, hour: 23, minute: 40))!
    var unfilled = UnfilledChats()
    unfilled.record(phone: "+41 79 111 11 11", at: morning, calendar: calendar)
    unfilled.record(phone: "+41 79 222 22 22", at: morning, calendar: calendar)
    unfilled.record(phone: "+41 79 333 33 33", at: morning, calendar: calendar)
    let records: [String: UnfilledChats.RecordState] = ["41791111111": .at(morning.timeIntervalSince1970 * 1000), "41792222222": .none]
    let open = unfilled.unfilled(now: night, calendar: calendar) { records[$0] ?? .unknown }
    check(open == ["41792222222"], "bugün kaydı olan sayılmaz, henüz okunmayan sayılmaz, kaydı olmayan sayılır")
    check(!unfilled.shouldNotify(now: morning, hour: 23, minute: 30, calendar: calendar), "gün sonu saatinden önce bildirim yok")
    check(unfilled.shouldNotify(now: night, hour: 23, minute: 30, calendar: calendar), "gün sonu saatinde bildirim")
    unfilled.notifiedDay = UnfilledChats.dayKey(night, calendar: calendar)
    check(!unfilled.shouldNotify(now: night, hour: 23, minute: 30, calendar: calendar), "gün sonu bildirimi günde bir kez")
    let tomorrow = calendar.date(byAdding: .day, value: 1, to: morning)!
    check(unfilled.roll(to: tomorrow, calendar: calendar) && unfilled.typed.isEmpty, "yeni günde sayaç sıfırlanır")

    check(VoiceAliasPicker.pick(account: "Lara", aliases: ["Sarah"], override: nil) == "Sarah", "tek ses varsa her hesapta o")
    check(VoiceAliasPicker.pick(account: "Mia", aliases: ["Lara", "Mia"], override: nil) == "Mia", "hesap adıyla aynı takma ad seçilir")
    check(VoiceAliasPicker.pick(account: "Mia", aliases: ["Lara sesi", "Mia sesi"], override: nil) == "Mia sesi", "takma adda hesap adı geçerse o")
    check(VoiceAliasPicker.pick(account: "Mia", aliases: ["Lara", "Sarah"], override: "sarah") == "Sarah", "elle seçim önce gelir")
    check(VoiceAliasPicker.pick(account: "Nina", aliases: ["Lara", "Mia"], override: nil) == nil, "eşleşme yoksa tahmin edilmez")
}

// MARK: - Sürekli açık (gerçek macOS uyku engeli; kendi süreci, ayar yazmaz)

section("CANLI sürekli açık — macOS uyku engeli")
do {
    let suite = "gozcu.test.surekliacik.\(getpid())"
    let defaults = UserDefaults(suiteName: suite)!
    let awake = KeepAwake(defaults: defaults)
    check(!awake.savedChoice && !awake.isOn, "ilk kurulumda kapalı")
    check(!KeepAwake.systemSeesAssertion(), "kapalıyken sistemde engel yok")
    check(awake.set(true) && awake.isOn, "açılır")
    check(KeepAwake.systemSeesAssertion(), "macOS engeli bu süreç adına kayıtlı görüyor")
    check(awake.set(true) && KeepAwake.systemSeesAssertion(), "iki kez açmak tek engel bırakır")
    check(KeepAwake(defaults: defaults).savedChoice, "seçim hatırlanır")
    let second = KeepAwake(defaults: defaults)
    check(second.restore() && second.isOn, "yeniden açılışta son seçim uygulanır")
    second.set(false, remember: false)
    check(awake.set(false) && !awake.isOn, "kapanır")
    check(!KeepAwake.systemSeesAssertion(), "kapatınca sistemdeki engel kalkar")
    check(!KeepAwake(defaults: defaults).savedChoice, "kapalı seçimi de hatırlanır")
    defaults.removePersistentDomain(forName: suite)
}

section("Raporlar: maskeleme, imza, sınırlar, kuyruk (Windows ile aynı kurallar)")
do {
    for (girdi, beklenen) in [
        ("başlık +41 79 845 79 55 okundu", "başlık …55 okundu"),
        ("numara +41798457955", "numara …55"),
        ("(0532) 123-45-67 aradı", "…67 aradı"),
        ("kişi 0090 505 991 58 41", "kişi …41"),
        ("liste …53 · 25 ms · 12345", "liste …53 · 25 ms · 12345"),
        ("hesap Mia: 3 sayfa", "hesap Mia: 3 sayfa"),
        ("2026-12-09 10:42:01 Gözcü başladı 3.4.0", "2026-12-09 10:42:01 Gözcü başladı 3.4.0"),
        ("07:38:32 · 575 ms · numara +41 79 845 79 53", "07:38:32 · 575 ms · numara …53"),
        ("2026-12-09T07:38:32Z sohbet: numara +41 79 845 79 53", "2026-12-09T07:38:32Z sohbet: numara …53"),
        ("giriş ali.veli+x@ornek.com.tr tamam", "giriş e-posta tamam"),
        ("12   34   56 · 3 ayraç ayırır", "12   34   56 · 3 ayraç ayırır"),
    ] {
        check(RaporKurallari.maskele(girdi) == beklenen, "maskele: \(girdi) → \(RaporKurallari.maskele(girdi))")
    }
    for (satir, hata) in [
        ("başlık okunamadı: COMException", true), ("ayarlar yazılamadı: IOException", true),
        ("erişim: indirme hatası: zaman aşımı", true), ("erişim tt: başarısız — bağlantı yok", true),
        ("erişim: tt yetmedi — 2/5", true), ("beklenmeyen hata: System.NullReferenceException", true),
        ("noktalama: kayıtlı kısayol kullanılamıyor (Ctrl+V)", true), ("proje yüklenemedi: zaman aşımı", true),
        ("  Erişilebilirlik izni yok — işlem yapılmadı", true),
        ("Gözcü başladı 3.4.0", false), ("Payda girişi yapıldı", false), ("hatırlatma bildirildi", false),
        ("rapor: kuyruk 0", false), ("ses üretildi (1200 bayt, 40 karakter)", false), ("proje yüklendi: 3 hesap", false),
        ("pano: ⌘C sonrası pano değişmedi (seçim yok ya da uygulama kopyalamadı)", true),
    ] {
        check(RaporKurallari.hataMi(satir) == hata, "hata satırı: \(satir) → \(hata)")
    }
    let a = RaporKurallari.imza(alan: "erişim", ileti: #"C:\Users\ali\AppData\x.dll kopyalanamadı (hata 5)"#)
    let b = RaporKurallari.imza(alan: "erişim", ileti: #"C:\Users\veli\AppData\y.dll kopyalanamadı (hata 32)"#)
    check(a == b && a == "erişim/<yol> kopyalanamadı (hata #)", "imza rakam ve yolları soyutlar: \(a)")
    check(RaporKurallari.imza(alan: "x", ileti: "/Users/sami/Library/Logs/a.log yazılamadı") == "x/<yol> yazılamadı", "imza Mac yolu")
    check(RaporKurallari.imza(alan: "x", ileti: String(repeating: "a", count: 500)).count <= RaporKurallari.imzaSiniri, "imza ≤ 200")
    check(RaporKurallari.ayir("erişim: indirme hatası: x") == ("erişim", "indirme hatası: x"), "satır alana ayrılır")
    check(RaporKurallari.ayir("beklenmeyen bir şey oldu").alan == "beklenmeyen", "iki noktasız satırda ilk sözcük alan")

    let id = RaporKurallari.kimlik(kurulum: "3f2a9c1e-77aa-4b1c", ms: 1_796_803_339_825, rastgele: "ab12")
    check(id == "3f2a9c1e-1796803339825-ab12" && RaporKurallari.kimlikGecerli(id), "kimlik biçimi: \(id)")
    check(!RaporKurallari.kimlikGecerli("a/b") && !RaporKurallari.kimlikGecerli(String(repeating: "a", count: 41)), "geçersiz kimlik")
    check(RaporKurallari.izKirp(String(repeating: "x", count: 100_000)).count == RaporKurallari.izSiniri
          && RaporKurallari.izKirp("a" + String(repeating: "x", count: 100_000)).hasPrefix("…x"), "iz sondan kırpılır")
    check(RaporKurallari.ozetKirp(String(repeating: "y", count: 900) + "\nz").count == 500
          && !RaporKurallari.ozetKirp("a\nb").contains("\n"), "özet tek satır, ≤ 500")

    check(RaporKurallari.kuyrukKarari(durum: 200) == .gonderildi && RaporKurallari.kuyrukKarari(durum: 204).silinsin,
          "2xx gönderildi")
    check([400, 401, 403].allSatisfy { RaporKurallari.kuyrukKarari(durum: $0) == .reddedildi }, "400/401/403 atılır")
    check([nil, 500, 503, 429, 404].allSatisfy { RaporKurallari.kuyrukKarari(durum: $0) == .kalsin }, "ağ hatası/5xx kalır")
    let dosyalar = (0..<55).map { String(format: "%013d~x.json", 1_000 + $0) }
    let fazla = RaporKurallari.fazlalar(dosyalar.shuffled())
    check(fazla.count == 5 && fazla == Array(dosyalar.prefix(5)), "kuyruk 50'yi aşınca en eskiler silinir")

    check(RaporKurallari.adres(ortam: ["GOZCU_RAPOR_ADRESI": "kapali"]) == nil, "adres: kapali → kapalı")
    check(RaporKurallari.adres(ortam: ["GOZCU_RAPOR_ADRESI": "http://127.0.0.1:9/"]) == "http://127.0.0.1:9", "adres: değer yerine geçer")
    check(RaporKurallari.adres(ortam: ["GITHUB_ACTIONS": "true"]) == nil, "adres: CI'da kapalı")
    check(RaporKurallari.adres(ortam: ["GITHUB_ACTIONS": "true", "GOZCU_RAPOR_ADRESI": "http://x"]) == "http://x", "adres: CI'da açık adres")
    check(RaporKurallari.adres(ortam: [:]) == RaporKurallari.varsayilanAdres, "adres: varsayılan")

    var takvim = Calendar(identifier: .gregorian)
    takvim.timeZone = TimeZone(identifier: "Europe/Istanbul")!
    let t0 = takvim.date(from: DateComponents(year: 2026, month: 12, day: 9, hour: 10))!
    var s = RaporSiniri()
    check(s.karar(.hata, imza: "a", simdi: t0, takvim: takvim) == (true, 1), "ilk hata gönderilir")
    check(s.karar(.hata, imza: "a", simdi: t0.addingTimeInterval(60), takvim: takvim).gonder == false, "aynı hata 6 sa içinde bastırılır")
    _ = s.karar(.hata, imza: "a", simdi: t0.addingTimeInterval(120), takvim: takvim)
    check(s.karar(.hata, imza: "b", simdi: t0.addingTimeInterval(130), takvim: takvim).gonder, "başka imza gönderilir")
    check(s.karar(.hata, imza: "a", simdi: t0.addingTimeInterval(6 * 3600 + 1), takvim: takvim) == (true, 3),
          "6 sa sonra gönderilir, arada görülenler sayılır (3)")
    check(s.karar(.eksik, imza: "e", simdi: t0, takvim: takvim).gonder
          && !s.karar(.eksik, imza: "e", simdi: t0.addingTimeInterval(1800), takvim: takvim).gonder
          && s.karar(.eksik, imza: "e", simdi: t0.addingTimeInterval(3601), takvim: takvim).gonder, "eksik: saatte 1")
    var c = RaporSiniri()
    let cokme = (0..<12).map { c.karar(.cokme, imza: "c\($0)", simdi: t0.addingTimeInterval(Double($0)), takvim: takvim).gonder }
    check(cokme.filter { $0 }.count == 10, "çökme: günde en çok 10")
    var t = RaporSiniri()
    let toplam = (0..<70).map { t.karar(.hata, imza: "h\($0)", simdi: t0.addingTimeInterval(Double($0)), takvim: takvim).gonder }
    check(toplam.filter { $0 }.count == 60, "toplam: günde en çok 60")
    check(t.karar(.nabiz, imza: "nabiz", simdi: t0.addingTimeInterval(100), takvim: takvim).gonder == false, "toplam sınır nabzı da kapsar")
    check(t.karar(.nabiz, imza: "nabiz", simdi: t0.addingTimeInterval(86_400), takvim: takvim).gonder, "yeni günde sınır sıfırlanır")
    check(t.sayaclariAl()["hata|h0"] == 1 && t.sayaclariAl().isEmpty, "nabız sayaçları alınınca sıfırlanır")
    let kodlu = try! JSONDecoder().decode(RaporSiniri.self, from: try! JSONEncoder().encode(s))
    check(kodlu == s, "sınır durumu diske yazılıp okunur")

    var iz = PaydaOkumaIzleyici()
    func olay(_ numara: String? = nil, ad: Bool = false, acik: Bool = true, belirsiz: Bool = false) -> PaydaOkumaOlayi {
        PaydaOkumaOlayi(uygulama: "Ferdium", hesap: "Mia", numaraMaskeli: numara, adVar: ad, sohbetAcik: acik, belirsiz: belirsiz, ms: 30)
    }
    check(iz.isle(olay("…53"), simdi: t0).durumSatiri == "payda okuma: Ferdium·Mia numara …53 (30 ms)", "okuma durum satırı")
    check(iz.isle(olay("…53"), simdi: t0.addingTimeInterval(1.5)).durumSatiri == nil, "aynı durum tekrar yazılmaz")
    var eksikler: [String] = []
    for i in 0...25 { if let e = iz.isle(olay(), simdi: t0.addingTimeInterval(3 + Double(i) * 1.5)).eksik { eksikler.append(e.imza) } }
    check(eksikler == ["payda-okuma/baslik-yok"], "30 sn okunamayan açık sohbet → tek eksik: \(eksikler)")
    var iz2 = PaydaOkumaIzleyici()
    var kopuk: [String] = []
    for i in 0...25 { if let e = iz2.isle(olay(), simdi: t0.addingTimeInterval(Double(i) * 8)).eksik { kopuk.append(e.imza) } }
    check(kopuk.isEmpty, "okumalar arası kopukluk sayacı sıfırlar (uygulama arkadaydı)")
    var iz3 = PaydaOkumaIzleyici()
    var kapali: [String] = []
    for i in 0...25 { if let e = iz3.isle(olay(acik: false), simdi: t0.addingTimeInterval(Double(i) * 1.5)).eksik { kapali.append(e.imza) } }
    check(kapali.isEmpty, "sohbet açık değilken (liste ekranı) eksik sayılmaz")
    var iz4 = PaydaOkumaIzleyici()
    var belirsiz: [String] = []
    for i in 0...8 { if let e = iz4.isle(olay(belirsiz: true), simdi: t0.addingTimeInterval(Double(i) * 1.5)).eksik { belirsiz.append(e.imza) } }
    check(belirsiz == ["payda-okuma/hesap-belirsiz"], "Ferdium'da 10 sn belirsiz hesap → eksik: \(belirsiz)")
    let ist = iz.istatistikAl()
    check(ist["okunan"] == 2 && ist["okunamayan"] == 26 && ist["ortalamaMs"] == 30, "okuma istatistiği: \(ist)")

    let ips = """
    {"app_name":"Gozcu","app_version":"3.4.0","bug_type":"309"}
    {"exception":{"type":"EXC_BAD_ACCESS","signal":"SIGSEGV"},"faultingThread":1,"usedImages":[{"name":"Gozcu"},{"name":"libsystem_kernel.dylib"}],"threads":[{"frames":[]},{"frames":[{"imageIndex":1,"symbol":"__pthread_kill"},{"imageIndex":0,"symbol":"ChatIdentityReader.read(_:)"}]}],"crashInfo":{"message":"Fatal error: +41 79 845 79 55"}}
    """
    let ozet = CokmeOzeti.ozetle(ips)
    check(ozet?.ozet.contains("EXC_BAD_ACCESS") == true && ozet?.ozet.contains("Gozcu ChatIdentityReader.read(_:)") == true,
          "çökme özeti: istisna + ilk Gözcü çerçevesi: \(ozet?.ozet ?? "-")")
    check(ozet?.ayrinti.contains("…55") == true && ozet?.ayrinti.contains("845 79") == false, "çökme ayrıntısı maskeli")
    check(ozet?.imza.hasPrefix("cokme/") == true, "çökme imzası")
    func yoldan(_ yol: String) -> CokmeOzeti.Ozet? {
        CokmeOzeti.ozetle(ips.replacingOccurrences(of: "{\"exception\"", with: "{\"procPath\":\"\(yol)\",\"exception\""))
    }
    check(yoldan("/Applications/Gozcu.app/Contents/MacOS/Gozcu") == ozet && ozet != nil, "kurulu uygulamanın çökmesi raporlanır")
    check(yoldan("/Users/USER/Desktop/*/Gozcu") == nil, "OLUMSUZ: geliştirme kopyasının çökmesi kullanıcınınki sayılmaz")
    check(CokmeOzeti.ozetle("bozuk") == nil, "bozuk .ips özetlenmez")
}

do {
    section("Sami Bot onay — kanonik serileştirme (bot imzayı buna göre doğrular)")
    func govde(_ b: SamiOnayBelge) -> String { String(decoding: SamiOnay.kanonikGovde(b), as: UTF8.self) }

    // Python: json.dumps(belge, sort_keys=True, separators=(",",":"), ensure_ascii=False)
    let bos = SamiOnayBelge(surum: 1, cihazlar: [], guncelleme: 1_700_000_000)
    check(govde(bos) == #"{"cihazlar":[],"guncelleme":1700000000,"surum":1}"#,
          "boş cihaz listesi kanonik: \(govde(bos))")

    let tek = SamiOnayBelge(surum: 1, cihazlar: [SamiCihaz(id: "ABC-123", isim: "Sami", bitis: 0)],
                            guncelleme: 1_700_000_000)
    check(govde(tek) == #"{"cihazlar":[{"bitis":0,"id":"ABC-123","isim":"Sami"}],"guncelleme":1700000000,"surum":1}"#,
          "tek cihaz kanonik: \(govde(tek))")

    // Türkçe + tırnak + ters eğik çizgi kaçışı (ensure_ascii=False → ham UTF-8)
    let coklu = SamiOnayBelge(surum: 1, cihazlar: [
        SamiCihaz(id: "UUID1", isim: "Sami MacBook Pro üğişçö", bitis: 1_800_000_000),
        SamiCihaz(id: "UUID2", isim: "İş \"Mac\" \\ß", bitis: 0),
    ], guncelleme: 1_734_300_000)
    let beklenen = #"{"cihazlar":[{"bitis":1800000000,"id":"UUID1","isim":"Sami MacBook Pro üğişçö"},{"bitis":0,"id":"UUID2","isim":"İş \"Mac\" \\ß"}],"guncelleme":1734300000,"surum":1}"#
    check(govde(coklu) == beklenen, "çok cihaz + kaçış kanonik: \(govde(coklu))")

    // Yaz → ayrıştır turu aynı değerleri korur (bot yeniden-serileştirip doğrular)
    if let veri = try? SamiOnay.dosyaVerisi(coklu, imzaB64: "AAAA"),
       let (geri, imza) = SamiOnay.belgeyiAyristir(veri) {
        check(imza == "AAAA", "dosya imzası geri okunur")
        check(govde(geri) == beklenen, "dosya turu kanonik gövdeyi korur")
    } else {
        check(false, "dosyaVerisi/belgeyiAyristir turu başarısız")
    }

    // Kontrol karakteri kaçışı (Python ile birebir: \u001f, \n vb.)
    let kontrol = SamiOnayBelge(surum: 1,
                                cihazlar: [SamiCihaz(id: "X", isim: "a\nb\u{1f}c", bitis: 0)],
                                guncelleme: 0)
    check(govde(kontrol) == #"{"cihazlar":[{"bitis":0,"id":"X","isim":"a\nb\u001fc"}],"guncelleme":0,"surum":1}"#,
          "kontrol karakteri kaçışı: \(govde(kontrol))")

    // İzinsiz denemeler (JSONL) okuma
    check(SamiOnay.denemeleriOku(from: tmpRoot.appendingPathComponent("yok.jsonl")).isEmpty,
          "deneme dosyası yoksa boş liste")
    let jsonl = """
    {"id":"a1","bilgisayar":"Yabancı Mac","kullanici":"biri","ip":"1.2.3.4","model":"MacBookPro","surum":"3.5.0","saat_dilimi":"Europe/Istanbul","zaman":"2026-12-16 14:00","sebep":"cihaz onaylı değil","ts":1766000000}

    bozuk satır atlanır
    {"id":"a2","bilgisayar":"İş Mac üğ","sebep":"süre doldu","ts":1766000500}
    """
    let dosya = tmpRoot.appendingPathComponent("denemeler.jsonl")
    try? FileManager.default.createDirectory(at: tmpRoot, withIntermediateDirectories: true)
    try? jsonl.write(to: dosya, atomically: true, encoding: .utf8)
    let denemeler = SamiOnay.denemeleriOku(from: dosya)
    check(denemeler.count == 2, "2 geçerli kayıt okunur (bozuk satır atlanır): \(denemeler.count)")
    check(denemeler.first?.kayitId == "a2", "en yeni (ts) önce sıralanır: \(denemeler.first?.kayitId ?? "-")")
    check(denemeler.last?.bilgisayar == "Yabancı Mac" && denemeler.last?.ip == "1.2.3.4", "alanlar doğru okunur")
    check(Set(denemeler.map(\.id)).count == 2, "satır kimlikleri benzersiz")
}

try? FileManager.default.removeItem(at: tmpRoot)
print("\n\(failed == 0 ? "GEÇTİ" : "KALDI"): \(passed) kontrol geçti, \(failed) başarısız")
exit(failed == 0 ? 0 : 1)
