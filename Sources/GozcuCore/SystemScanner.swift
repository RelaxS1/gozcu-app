import Darwin
import Foundation

public enum LaunchDomain: String, Codable, Equatable {
    /// ~/Library/LaunchAgents — oturum alanı, dosya kullanıcıya ait.
    case user
    /// /Library/LaunchAgents — oturum alanı, dosya root'a ait.
    case global
    /// /Library/LaunchDaemons — sistem alanı (root olarak çalışır).
    case system

    public var needsAdmin: Bool { self != .user }

    public func target(uid: UInt32) -> String {
        self == .system ? "system" : "gui/\(uid)"
    }

    public var title: String {
        switch self {
        case .user: return "Oturum ajanı"
        case .global: return "Ortak ajan"
        case .system: return "Sistem servisi (root)"
        }
    }
}

public enum LaunchState: Equatable {
    case running, loaded, blocked, unloaded
}

public struct LaunchItem: Equatable {
    public let label: String
    public let plistPath: String
    public let program: String?
    public let domain: LaunchDomain
    public let runAtLoad: Bool
    public let keepAlive: Bool
    public var state: LaunchState

    public init(label: String, plistPath: String, program: String?, domain: LaunchDomain,
                runAtLoad: Bool, keepAlive: Bool, state: LaunchState) {
        self.label = label
        self.plistPath = plistPath
        self.program = program
        self.domain = domain
        self.runAtLoad = runAtLoad
        self.keepAlive = keepAlive
        self.state = state
    }
}

public struct SystemItem: Identifiable, Equatable {
    public enum Section: Int, Equatable { case network, startup, extensions }
    public enum State: Equatable {
        case active(String), idle(String), blocked, info(String)
    }
    public enum Payload: Equatable {
        case dns(service: String, servers: [String])
        case proxy(ProxyInfo)
        case vpn(VPNConfig)
        case hosts(entries: [String])
        case resolverFile(path: String)
        case launch(LaunchItem)
        case sysext(SysExt)
    }

    /// Kalıcı kimlik: içerik değişirse (ör. DNS sunucuları) anahtar da değişir → YENİ.
    public let id: String
    public let section: Section
    public let symbol: String
    public let title: String
    public let detail: String
    public let state: State
    public var isNew: Bool
    public let payload: Payload
}

public struct LaunchLocation {
    public let directory: String
    public let domain: LaunchDomain

    public init(directory: String, domain: LaunchDomain) {
        self.directory = directory
        self.domain = domain
    }

    public static var standard: [LaunchLocation] {
        [
            LaunchLocation(directory: NSHomeDirectory() + "/Library/LaunchAgents", domain: .user),
            LaunchLocation(directory: "/Library/LaunchAgents", domain: .global),
            LaunchLocation(directory: "/Library/LaunchDaemons", domain: .system),
        ]
    }
}

public final class SystemScanner {
    let runner: CommandRunner
    let store: StateStore
    let locations: [LaunchLocation]
    let uid: UInt32
    let hostsPath: String
    let resolverDir: String
    /// Testlerde ağ/uzantı taramasını kapatmak için.
    public var includeNetwork = true

    public init(runner: CommandRunner = SystemCommandRunner(), store: StateStore,
                locations: [LaunchLocation] = LaunchLocation.standard, uid: UInt32 = getuid(),
                hostsPath: String = "/etc/hosts", resolverDir: String = "/etc/resolver") {
        self.runner = runner
        self.store = store
        self.locations = locations
        self.uid = uid
        self.hostsPath = hostsPath
        self.resolverDir = resolverDir
    }

    private func sh(_ exe: String, _ args: [String]) -> ShellResult {
        runner.run([Cmd(exe, args)], admin: false, prompt: "")
    }

    // MARK: Başlangıç öğeleri

    public func launchItems(runningPaths: Set<String>) -> [LaunchItem] {
        let guiTarget = "gui/\(uid)"
        let guiDisabled = Parsers.disabledServices(sh("/bin/launchctl", ["print-disabled", guiTarget]).out)
        let sysDisabled = Parsers.disabledServices(sh("/bin/launchctl", ["print-disabled", "system"]).out)
        let guiList = Parsers.launchctlList(sh("/bin/launchctl", ["list"]).out)
        var items: [LaunchItem] = []
        for loc in locations {
            let files = (try? FileManager.default.contentsOfDirectory(atPath: loc.directory)) ?? []
            for f in files.sorted() where f.hasSuffix(".plist") {
                let path = loc.directory + "/" + f
                guard let data = FileManager.default.contents(atPath: path),
                      let plist = (try? PropertyListSerialization.propertyList(from: data, format: nil))
                        as? [String: Any] else { continue }
                let label = (plist["Label"] as? String) ?? String(f.dropLast(6))
                let program = (plist["Program"] as? String)
                    ?? (plist["ProgramArguments"] as? [String])?.first
                let keepAlive: Bool = {
                    if let b = plist["KeepAlive"] as? Bool { return b }
                    return plist["KeepAlive"] is [String: Any]
                }()
                let disabled = (loc.domain == .system ? sysDisabled : guiDisabled)[label] ?? false
                var running = false
                var loaded = false
                if loc.domain == .system {
                    loaded = sh("/bin/launchctl", ["print", "system/\(label)"]).ok
                } else if let entry = guiList[label] {
                    loaded = true
                    running = entry != nil
                }
                // Genel yorumlayıcı (bash/python) yolu eşleşmesi yanıltır; yalnız özgün ikili için.
                if !running, let p = program, runningPaths.contains(p),
                   !p.hasPrefix("/bin/"), !p.hasPrefix("/usr/bin/") {
                    running = true
                }
                let state: LaunchState = running ? .running
                    : disabled ? .blocked
                    : loaded ? .loaded : .unloaded
                items.append(LaunchItem(
                    label: label, plistPath: path, program: program, domain: loc.domain,
                    runAtLoad: (plist["RunAtLoad"] as? Bool) ?? false, keepAlive: keepAlive,
                    state: state))
            }
        }
        return items
    }

    /// Teknik etiket yerine tanınır ad: programın uygulama paketi ya da ikili adı.
    /// Yorumlayıcıyla (bash/python) çalışan betiklerde etiket daha anlamlıdır.
    public static func friendlyName(label: String, program: String?) -> String {
        guard let p = program, !p.isEmpty else { return label }
        if let root = Grouper.bundleRoot(of: p) {
            return ((root as NSString).lastPathComponent as NSString).deletingPathExtension
        }
        let base = (p as NSString).lastPathComponent
        return base.isEmpty || Grouper.isInterpreter(base) ? label : base
    }

    // MARK: Tam tarama

    public func scan(runningPaths: Set<String>) -> [SystemItem] {
        var items: [SystemItem] = []
        if includeNetwork { items += networkItems() }

        for li in launchItems(runningPaths: runningPaths) {
            let state: SystemItem.State
            switch li.state {
            case .running: state = .active("Çalışıyor")
            case .loaded: state = .idle("Beklemede")
            case .blocked: state = .blocked
            case .unloaded: state = .idle("Yüklü değil")
            }
            let title = Self.friendlyName(label: li.label, program: li.program)
            var detail = (title == li.label ? "" : li.label + " · ") + li.domain.title
            if li.keepAlive { detail += " · sürekli açık" } else if li.runAtLoad { detail += " · açılışta" }
            items.append(SystemItem(
                id: "launch|" + li.plistPath, section: .startup,
                symbol: li.domain == .system ? "gearshape.2" : "play.circle",
                title: title, detail: detail, state: state, isNew: false, payload: .launch(li)))
        }

        if includeNetwork {
            for e in Parsers.systemExtensions(sh("/usr/bin/systemextensionsctl", ["list"]).out) {
                let kind: String
                switch e.category {
                case let c where c.contains("network"): kind = "Ağ uzantısı"
                case let c where c.contains("endpoint"): kind = "Güvenlik uzantısı"
                case let c where c.contains("driver"): kind = "Sürücü uzantısı"
                case let c where c.contains("cmio"): kind = "Kamera uzantısı"
                default: kind = "Sistem uzantısı"
                }
                items.append(SystemItem(
                    id: "sysext|" + e.bundleID, section: .extensions, symbol: "puzzlepiece.extension",
                    title: e.name.isEmpty ? e.bundleID : e.name,
                    detail: kind + " · " + e.bundleID,
                    state: e.enabled && e.active ? .active("Etkin") : .idle("Pasif"),
                    isNew: false, payload: .sysext(e)))
            }
        }

        store.establishBaseline(items.map(\.id))
        return items.map { item in
            var item = item
            item.isNew = !store.isAcknowledged(item.id)
            return item
        }
    }

    func networkItems() -> [SystemItem] {
        var items: [SystemItem] = []
        let services = Parsers.services(sh("/usr/sbin/networksetup", ["-listallnetworkservices"]).out)
        var manual: [String] = []
        for svc in services {
            let servers = Parsers.dnsServers(sh("/usr/sbin/networksetup", ["-getdnsservers", svc]).out)
            guard !servers.isEmpty else { continue }
            manual += servers
            let provider = servers.compactMap(Parsers.dnsProvider).first
            items.append(SystemItem(
                id: "dns|\(svc)|" + servers.joined(separator: ","), section: .network,
                symbol: "network",
                title: "DNS · \(svc)" + (provider.map { " — \($0)" } ?? ""),
                detail: "Elle ayarlı: " + servers.joined(separator: ", "),
                state: .active("Özel"), isNew: false,
                payload: .dns(service: svc, servers: servers)))
        }
        // Elle ayarlanmamış ama etkin çözümleyici farklıysa bir yazılım (VPN/uzantı) koymuştur.
        let effective = Parsers.primaryResolver(sh("/usr/sbin/scutil", ["--dns"]).out)
        if let provider = effective.compactMap(Parsers.dnsProvider).first,
           !effective.contains(where: manual.contains) {
            items.append(SystemItem(
                id: "dns-etkin|" + effective.joined(separator: ","), section: .network,
                symbol: "network.badge.shield.half.filled",
                title: "Etkin DNS — \(provider)",
                detail: "Bir yazılım tarafından atanmış: " + effective.joined(separator: ", "),
                state: .info("Bilgi"), isNew: false,
                payload: .dns(service: "", servers: effective)))
        }

        let proxy = Parsers.proxy(sh("/usr/sbin/scutil", ["--proxy"]).out)
        if !proxy.isEmpty {
            items.append(SystemItem(
                id: "proxy|" + proxy.kinds.joined(separator: ",") + "|" + (proxy.endpoint ?? ""),
                section: .network, symbol: "arrow.triangle.branch",
                title: "Vekil sunucu (" + proxy.kinds.joined(separator: ", ") + ")",
                detail: "Trafik şuradan geçiyor: " + (proxy.endpoint ?? "bilinmiyor"),
                state: .active("Etkin"), isNew: false, payload: .proxy(proxy)))
        }

        for v in Parsers.vpnConfigs(sh("/usr/sbin/scutil", ["--nc", "list"]).out) {
            items.append(SystemItem(
                id: "vpn|" + v.id, section: .network, symbol: "lock.shield",
                title: "VPN · " + v.name,
                detail: v.bundleID ?? "VPN yapılandırması",
                state: v.connected ? .active("Bağlı") : .idle("Bağlı değil"),
                isNew: false, payload: .vpn(v)))
        }

        if let text = try? String(contentsOfFile: hostsPath, encoding: .utf8) {
            let custom = Parsers.customHosts(text)
            if !custom.isEmpty {
                items.append(SystemItem(
                    id: "hosts|\(custom.count)", section: .network, symbol: "doc.text.magnifyingglass",
                    title: "hosts dosyası",
                    detail: "\(custom.count) özel yönlendirme: " + custom.prefix(2).joined(separator: "; "),
                    state: .info("Bilgi"), isNew: false, payload: .hosts(entries: custom)))
            }
        }
        let resolvers = (try? FileManager.default.contentsOfDirectory(atPath: resolverDir)) ?? []
        for f in resolvers.sorted() where !f.hasPrefix(".") {
            items.append(SystemItem(
                id: "resolver|" + f, section: .network, symbol: "doc.badge.gearshape",
                title: "Alan adı çözümleyici · " + f,
                detail: "\(resolverDir)/\(f) — bu alan adı için özel DNS",
                state: .info("Bilgi"), isNew: false,
                payload: .resolverFile(path: resolverDir + "/" + f)))
        }
        return items
    }
}
