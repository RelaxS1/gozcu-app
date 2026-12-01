import Foundation

public struct VPNConfig: Equatable {
    public let id: String
    public let name: String
    public let connected: Bool
    public let status: String
    public let bundleID: String?

    public init(id: String, name: String, connected: Bool, status: String, bundleID: String?) {
        self.id = id
        self.name = name
        self.connected = connected
        self.status = status
        self.bundleID = bundleID
    }
}

public struct SysExt: Equatable {
    public let category: String
    public let teamID: String
    public let bundleID: String
    public let name: String
    public let state: String
    public let enabled: Bool
    public let active: Bool
}

public struct ProxyInfo: Equatable {
    /// "HTTP", "HTTPS", "SOCKS", "PAC"
    public var kinds: [String] = []
    public var endpoint: String?
    public var isEmpty: Bool { kinds.isEmpty }
}

public enum Parsers {
    /// `networksetup -listallnetworkservices` → etkin servis adları.
    public static func services(_ text: String) -> [String] {
        text.split(separator: "\n").map(String.init)
            .filter { !$0.contains("asterisk") && !$0.hasPrefix("*") && !$0.isEmpty }
    }

    /// `networksetup -getdnsservers <servis>` → elle girilmiş sunucular (yoksa boş).
    public static func dnsServers(_ text: String) -> [String] {
        text.split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { isAddress($0) }
    }

    public static func isAddress(_ s: String) -> Bool {
        guard !s.isEmpty, !s.contains(" ") else { return false }
        let v4 = s.split(separator: ".", omittingEmptySubsequences: false)
        if v4.count == 4, v4.allSatisfy({ UInt8($0) != nil }) { return true }
        return s.contains(":") && s.allSatisfy { $0.isHexDigit || $0 == ":" || $0 == "." || $0 == "%" }
    }

    /// `scutil --dns` → birincil çözümleyicinin (resolver #1) sunucuları.
    public static func primaryResolver(_ text: String) -> [String] {
        var servers: [String] = []
        var inFirst = false
        for line in text.split(separator: "\n", omittingEmptySubsequences: false) {
            let t = line.trimmingCharacters(in: .whitespaces)
            if t.hasPrefix("resolver #") {
                if inFirst { break }
                inFirst = t == "resolver #1"
                continue
            }
            if inFirst, t.hasPrefix("nameserver["), let v = t.split(separator: ":", maxSplits: 1).last {
                servers.append(v.trimmingCharacters(in: .whitespaces))
            }
        }
        return servers
    }

    /// `scutil --nc list`
    public static func vpnConfigs(_ text: String) -> [VPNConfig] {
        guard let re = try? NSRegularExpression(
            pattern: #"\(([^)]+)\)\s+([0-9A-Fa-f-]{36})\s.*?"([^"]+)"(?:.*\[[^:\]]*:([^\]]+)\])?"#)
        else { return [] }
        var out: [VPNConfig] = []
        for line in text.split(separator: "\n").map(String.init) {
            let range = NSRange(line.startIndex..., in: line)
            guard let m = re.firstMatch(in: line, range: range) else { continue }
            func g(_ i: Int) -> String? {
                Range(m.range(at: i), in: line).map { String(line[$0]) }
            }
            guard let status = g(1), let id = g(2), let name = g(3) else { continue }
            out.append(VPNConfig(id: id, name: name,
                                 connected: status == "Connected" || status == "Connecting",
                                 status: status, bundleID: g(4)))
        }
        return out
    }

    /// `scutil --proxy`
    public static func proxy(_ text: String) -> ProxyInfo {
        var dict: [String: String] = [:]
        for line in text.split(separator: "\n") {
            let parts = line.split(separator: ":", maxSplits: 1)
            guard parts.count == 2 else { continue }
            dict[parts[0].trimmingCharacters(in: .whitespaces)] =
                parts[1].trimmingCharacters(in: .whitespaces)
        }
        var info = ProxyInfo()
        func on(_ k: String) -> Bool { dict[k] == "1" }
        if on("HTTPEnable") {
            info.kinds.append("HTTP")
            if let h = dict["HTTPProxy"] { info.endpoint = h + (dict["HTTPPort"].map { ":\($0)" } ?? "") }
        }
        if on("HTTPSEnable") {
            info.kinds.append("HTTPS")
            if info.endpoint == nil, let h = dict["HTTPSProxy"] {
                info.endpoint = h + (dict["HTTPSPort"].map { ":\($0)" } ?? "")
            }
        }
        if on("SOCKSEnable") {
            info.kinds.append("SOCKS")
            if info.endpoint == nil, let h = dict["SOCKSProxy"] {
                info.endpoint = h + (dict["SOCKSPort"].map { ":\($0)" } ?? "")
            }
        }
        if on("ProxyAutoConfigEnable") {
            info.kinds.append("PAC")
            if info.endpoint == nil { info.endpoint = dict["ProxyAutoConfigURLString"] }
        }
        return info
    }

    /// `systemextensionsctl list`
    public static func systemExtensions(_ text: String) -> [SysExt] {
        var out: [SysExt] = []
        var category = ""
        for line in text.split(separator: "\n").map(String.init) {
            if line.hasPrefix("--- ") {
                category = line.dropFirst(4).split(separator: " ").first.map(String.init) ?? ""
                continue
            }
            let cols = line.split(separator: "\t", omittingEmptySubsequences: false).map(String.init)
            guard cols.count >= 6, cols[2] != "teamID" else { continue }
            let bundle = cols[3].split(separator: " ").first.map(String.init) ?? cols[3]
            out.append(SysExt(
                category: category, teamID: cols[2], bundleID: bundle, name: cols[4],
                state: cols[5].trimmingCharacters(in: CharacterSet(charactersIn: "[] ")),
                enabled: cols[0] == "*", active: cols[1] == "*"))
        }
        return out
    }

    /// `launchctl print-disabled <alan>` → etiket: engelli mi?
    public static func disabledServices(_ text: String) -> [String: Bool] {
        var out: [String: Bool] = [:]
        for line in text.split(separator: "\n") {
            let parts = line.components(separatedBy: "=>")
            guard parts.count == 2 else { continue }
            let label = parts[0].trimmingCharacters(in: CharacterSet(charactersIn: "\" \t"))
            let v = parts[1].trimmingCharacters(in: .whitespaces)
            guard !label.isEmpty else { continue }
            out[label] = (v == "disabled" || v == "true")
        }
        return out
    }

    /// `launchctl list` → etiket: pid (çalışmıyorsa nil)
    public static func launchctlList(_ text: String) -> [String: Int32?] {
        var out: [String: Int32?] = [:]
        for line in text.split(separator: "\n") {
            let cols = line.split(separator: "\t", omittingEmptySubsequences: false)
            guard cols.count == 3, cols[2] != "Label" else { continue }
            out[String(cols[2])] = Int32(cols[0])
        }
        return out
    }

    /// /etc/hosts içindeki macOS varsayılanı olmayan yönlendirmeler.
    public static func customHosts(_ text: String) -> [String] {
        let defaults: Set<String> = [
            "127.0.0.1 localhost", "255.255.255.255 broadcasthost", "::1 localhost",
            "fe80::1%lo0 localhost",
        ]
        var out: [String] = []
        for line in text.split(separator: "\n") {
            let noComment = line.split(separator: "#", maxSplits: 1, omittingEmptySubsequences: false)
                .first.map(String.init) ?? ""
            let norm = noComment.split(whereSeparator: { $0 == " " || $0 == "\t" }).joined(separator: " ")
            if norm.isEmpty || defaults.contains(norm) { continue }
            out.append(norm)
        }
        return out
    }

    static let dnsProviders: [(prefix: String, name: String)] = [
        ("94.140.14.", "AdGuard DNS"), ("94.140.15.", "AdGuard DNS"), ("2a10:50c0:", "AdGuard DNS"),
        ("1.1.1.", "Cloudflare"), ("1.0.0.", "Cloudflare"), ("2606:4700:4700:", "Cloudflare"),
        ("162.159.36.", "Cloudflare WARP"), ("127.0.2.", "Cloudflare WARP"),
        ("8.8.8.8", "Google DNS"), ("8.8.4.4", "Google DNS"), ("2001:4860:4860:", "Google DNS"),
        ("9.9.9.", "Quad9"), ("149.112.112.", "Quad9"),
        ("208.67.222.", "OpenDNS"), ("208.67.220.", "OpenDNS"),
        ("45.90.28.", "NextDNS"), ("45.90.30.", "NextDNS"),
        ("76.76.2.", "Control D"), ("76.76.10.", "Control D"),
        ("185.228.168.", "CleanBrowsing"), ("185.228.169.", "CleanBrowsing"),
        ("77.88.8.", "Yandex DNS"),
    ]

    public static func dnsProvider(for server: String) -> String? {
        dnsProviders.first { server.hasPrefix($0.prefix) }?.name
    }
}
