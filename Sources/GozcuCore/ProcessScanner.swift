import Darwin
import Foundation

public struct ProcRaw: Equatable {
    public let pid: Int32
    public let ppid: Int32
    public let uid: UInt32
    public let rssKB: UInt64
    public let cpu: Double
    public let path: String

    public init(pid: Int32, ppid: Int32, uid: UInt32, rssKB: UInt64, cpu: Double, path: String) {
        self.pid = pid
        self.ppid = ppid
        self.uid = uid
        self.rssKB = rssKB
        self.cpu = cpu
        self.path = path
    }

    public var name: String { (path as NSString).lastPathComponent }
}

public enum PSParser {
    public static let arguments = ["-axwwo", "pid=,ppid=,uid=,rss=,pcpu=,comm="]

    /// `ps -axwwo pid=,ppid=,uid=,rss=,pcpu=,comm=` çıktısı. Yol son sütundur ve boşluk içerebilir.
    public static func parse(_ text: String) -> [ProcRaw] {
        var result: [ProcRaw] = []
        for line in text.split(separator: "\n") {
            let parts = line.split(separator: " ", maxSplits: 5, omittingEmptySubsequences: true)
            guard parts.count == 6,
                  let pid = Int32(parts[0]), let ppid = Int32(parts[1]),
                  let uid = UInt32(parts[2]), let rss = UInt64(parts[3]),
                  let cpu = Double(parts[4].replacingOccurrences(of: ",", with: "."))
            else { continue }
            let path = parts[5].trimmingCharacters(in: .whitespaces)
            guard !path.isEmpty else { continue }
            result.append(ProcRaw(pid: pid, ppid: ppid, uid: uid, rssKB: rss, cpu: cpu, path: path))
        }
        return result
    }
}

public enum ProcInfo {
    /// Etkinlik İzleyici'nin "Bellek" sütunuyla aynı ölçü (phys_footprint).
    /// Başka kullanıcının süreçlerinde çekirdek izin vermez → nil (çağıran RSS'e düşer).
    public static func footprint(of pid: Int32) -> UInt64? {
        var info = rusage_info_v4()
        let r = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: rusage_info_t?.self, capacity: 1) {
                proc_pid_rusage(pid, RUSAGE_INFO_V4, $0)
            }
        }
        guard r == 0, info.ri_phys_footprint > 0 else { return nil }
        return info.ri_phys_footprint
    }

    /// Çalıştırılabilir dosyanın tam yolu (başka kullanıcıların süreçlerinde de çalışır).
    public static func path(of pid: Int32) -> String? {
        var buf = [CChar](repeating: 0, count: 4096)
        let n = proc_pidpath(pid, &buf, UInt32(buf.count))
        guard n > 0 else { return nil }
        let s = String(cString: buf)
        return s.hasPrefix("/") ? s : nil
    }

    /// KERN_PROCARGS2: argv. Yalnız kendi kullanıcımızın süreçlerinde çalışır.
    public static func arguments(of pid: Int32) -> [String] {
        var mib: [Int32] = [CTL_KERN, KERN_PROCARGS2, pid]
        var size = 0
        guard sysctl(&mib, 3, nil, &size, nil, 0) == 0, size > 4 else { return [] }
        var buf = [UInt8](repeating: 0, count: size)
        guard sysctl(&mib, 3, &buf, &size, nil, 0) == 0, size > 4 else { return [] }
        let argc = buf.withUnsafeBytes { $0.load(as: Int32.self) }
        var i = 4
        while i < size && buf[i] != 0 { i += 1 }   // çalıştırılabilir yol
        while i < size && buf[i] == 0 { i += 1 }   // dolgu
        var args: [String] = []
        while i < size && args.count < Int(argc) {
            let start = i
            while i < size && buf[i] != 0 { i += 1 }
            args.append(String(decoding: buf[start..<i], as: UTF8.self))
            i += 1
        }
        return args
    }
}

public struct AppInfo: Equatable {
    public let pid: Int32
    public let name: String
    public let bundleID: String?
    public let bundlePath: String?
    public let isRegular: Bool

    public init(pid: Int32, name: String, bundleID: String?, bundlePath: String?, isRegular: Bool) {
        self.pid = pid
        self.name = name
        self.bundleID = bundleID
        self.bundlePath = bundlePath
        self.isRegular = isRegular
    }
}

public struct ProcGroup: Identifiable, Equatable {
    public enum Kind: Equatable { case app, installed, system }

    public let id: String
    public var name: String
    public var detail: String
    public var iconPath: String?
    /// Temsilci çalıştırılabilir dosya yolu (Finder'da göstermek için).
    public var path: String
    public var pids: [Int32]
    public var memBytes: UInt64
    public var cpu: Double
    public var gpu: Double
    public var kind: Kind
    /// En az bir süreç başka kullanıcıya (çoğunlukla root) ait → kapatmak yönetici parolası ister.
    public var needsAdmin: Bool
    /// Kapatılması oturumu düşüren/sistemi kilitleyen çekirdek süreç.
    public var protected: Bool
    public var appPID: Int32?
    public var bundleID: String?
}

public struct ProcessSnapshot: Equatable {
    public var apps: [ProcGroup] = []
    public var installed: [ProcGroup] = []
    public var system: [ProcGroup] = []
    public var total: Int = 0
    public var allPaths: Set<String> = []

    public init() {}
}

public enum Grouper {
    /// Kapatılması oturumu düşüren ya da sistemi kararsızlaştıran süreçler.
    public static let protectedNames: Set<String> = [
        "kernel_task", "launchd", "WindowServer", "loginwindow", "logd", "opendirectoryd",
        "securityd", "runningboardd", "coreservicesd", "configd", "powerd", "notifyd",
        "diskarbitrationd", "watchdogd", "kernelmanagerd", "endpointsecurityd", "sandboxd",
        "tccd", "syspolicyd", "trustd", "launchservicesd", "UserEventAgent", "fseventsd",
    ]

    static let interpreters: Set<String> = [
        "bash", "sh", "zsh", "dash", "python", "python3", "Python", "node", "ruby", "perl",
        "java", "deno", "bun", "php", "osascript",
    ]

    static let systemPrefixes = ["/System/", "/usr/libexec/", "/usr/sbin/", "/sbin/", "/Library/Apple/"]

    /// macOS'un kendi parçası mı? /bin ve /usr/bin'deki genel araçlar (bash, python…)
    /// kullanıcı adına çalışıyorsa kullanıcının betiğidir, sistem servisi değil.
    public static func isSystem(path: String, uid: UInt32) -> Bool {
        if systemPrefixes.contains(where: path.hasPrefix) { return true }
        if path.hasPrefix("/usr/bin/") || path.hasPrefix("/bin/") || !path.hasPrefix("/") {
            return uid < 500
        }
        return false
    }

    /// `/Applications/X.app/Contents/…` → `/Applications/X.app` (en dıştaki paket).
    public static func bundleRoot(of path: String) -> String? {
        guard let r = path.range(of: ".app/") else { return nil }
        return String(path[path.startIndex..<r.lowerBound]) + ".app"
    }

    public static func isInterpreter(_ name: String) -> Bool {
        interpreters.contains(name) || name.hasPrefix("python3.") || name.hasPrefix("ruby")
    }

    /// Yorumlayıcı sürecinde asıl işi anlatan argüman: betik adı / modül / komut.
    public static func scriptLabel(args: [String]) -> String? {
        let rest = Array(args.dropFirst())
        guard !rest.isEmpty else { return nil }
        if let i = rest.firstIndex(of: "-m"), i + 1 < rest.count { return rest[i + 1] }
        if let i = rest.firstIndex(of: "-c"), i + 1 < rest.count {
            return String(rest[i + 1].prefix(48))
        }
        guard let first = rest.first(where: { !$0.hasPrefix("-") }) else { return nil }
        return first.contains("/") ? (first as NSString).lastPathComponent : String(first.prefix(48))
    }

    static func tilde(_ path: String, home: String) -> String {
        path.hasPrefix(home) ? "~" + path.dropFirst(home.count) : path
    }

    public static func group(
        procs: [ProcRaw],
        apps: [AppInfo],
        memory: (ProcRaw) -> UInt64,
        gpu: [Int32: Double],
        myUID: UInt32,
        myPID: Int32,
        home: String = NSHomeDirectory(),
        arguments: (Int32) -> [String] = ProcInfo.arguments,
        displayName: (String) -> String = { ($0 as NSString).lastPathComponent }
    ) -> ProcessSnapshot {
        var snap = ProcessSnapshot()
        snap.total = procs.count
        var byPID: [Int32: ProcRaw] = [:]
        for p in procs {
            byPID[p.pid] = p
            snap.allPaths.insert(p.path)
        }

        let regular = apps.filter { $0.isRegular && byPID[$0.pid] != nil && $0.pid != myPID }
        let regularByPID = Dictionary(regular.map { ($0.pid, $0) }, uniquingKeysWith: { a, _ in a })
        // En uzun paket yolu önce: iç içe paketlerde en yakın sahibi bulur.
        let byBundle = regular.filter { $0.bundlePath != nil }
            .sorted { $0.bundlePath!.count > $1.bundlePath!.count }

        func owner(of p: ProcRaw) -> Int32? {
            var cur: ProcRaw? = p
            var depth = 0
            while let c = cur, depth < 40 {
                if regularByPID[c.pid] != nil { return c.pid }
                if c.ppid <= 1 || c.ppid == c.pid { break }
                cur = byPID[c.ppid]
                depth += 1
            }
            for a in byBundle where p.path.hasPrefix(a.bundlePath! + "/") { return a.pid }
            return nil
        }

        var appGroups: [Int32: ProcGroup] = [:]
        for a in regular {
            appGroups[a.pid] = ProcGroup(
                id: "app:\(a.pid)", name: a.name, detail: "", iconPath: a.bundlePath ?? byPID[a.pid]?.path,
                path: a.bundlePath ?? byPID[a.pid]?.path ?? "", pids: [], memBytes: 0, cpu: 0, gpu: 0, kind: .app,
                needsAdmin: false, protected: false, appPID: a.pid, bundleID: a.bundleID)
        }
        var others: [String: ProcGroup] = [:]

        struct Identity {
            let key: String
            let name: String
            let detail: String
            let icon: String?
            let system: Bool
        }
        var identities: [Int32: Identity] = [:]

        /// launchd'nin hemen altındaki ata (Gözcü'nün kendisi ata sayılmaz).
        func topAncestor(of p: ProcRaw) -> ProcRaw {
            var cur = p
            var depth = 0
            while cur.ppid > 1, cur.ppid != cur.pid, cur.ppid != myPID, depth < 40,
                  let parent = byPID[cur.ppid] {
                cur = parent
                depth += 1
            }
            return cur
        }

        func identify(_ p: ProcRaw) -> Identity {
            let system = isSystem(path: p.path, uid: p.uid)
            var key: String
            var name: String
            var detail: String
            var icon: String?
            if let root = bundleRoot(of: p.path) {
                key = root
                name = displayName(root)
                if name.hasSuffix(".app") { name = String(name.dropLast(4)) }
                detail = tilde((root as NSString).deletingLastPathComponent, home: home)
                icon = root
            } else {
                key = p.path
                name = p.name
                detail = tilde((p.path as NSString).deletingLastPathComponent, home: home)
                icon = nil
                if !system, p.uid == myUID, isInterpreter(p.name),
                   let label = scriptLabel(args: arguments(p.pid)) {
                    key = p.path + "|" + label
                    name = label
                    detail = p.name
                }
            }
            return Identity(key: (system ? "sys:" : "ins:") + key, name: name, detail: detail,
                            icon: icon, system: system)
        }

        for p in procs where p.pid != myPID && p.pid > 0 {
            let mem = memory(p)
            let g = gpu[p.pid] ?? 0
            if let o = owner(of: p), var grp = appGroups[o] {
                grp.pids.append(p.pid)
                grp.memBytes += mem
                grp.cpu += p.cpu
                grp.gpu += g
                if p.uid != myUID { grp.needsAdmin = true }
                appGroups[o] = grp
                continue
            }
            // Süreç ağacı tek birimdir: bir betiğin/servisin başlattığı çocuklar onun satırına eklenir.
            let top = topAncestor(of: p)
            let identity: Identity
            if let cached = identities[top.pid] {
                identity = cached
            } else {
                identity = identify(top)
                identities[top.pid] = identity
            }
            let key = identity.key
            if var grp = others[key] {
                grp.pids.append(p.pid)
                grp.memBytes += mem
                grp.cpu += p.cpu
                grp.gpu += g
                if p.uid != myUID { grp.needsAdmin = true }
                others[key] = grp
            } else {
                others[key] = ProcGroup(
                    id: key, name: identity.name, detail: identity.detail, iconPath: identity.icon,
                    path: identity.icon ?? top.path, pids: [p.pid], memBytes: mem, cpu: p.cpu, gpu: g,
                    kind: identity.system ? .system : .installed,
                    needsAdmin: p.uid != myUID,
                    protected: identity.system && protectedNames.contains(top.name),
                    appPID: nil, bundleID: nil)
            }
        }

        snap.apps = appGroups.values.map { g in
            var g = g
            g.detail = g.pids.count > 1 ? "\(g.pids.count) süreç" : "1 süreç"
            return g
        }
        for var g in others.values {
            if g.pids.count > 1 { g.detail = "\(g.pids.count) süreç · " + g.detail }
            if g.kind == .system { snap.system.append(g) } else { snap.installed.append(g) }
        }
        return snap
    }
}

/// Canlı tarayıcı: ps + phys_footprint + GPU örnekleyici. Tek bir seri kuyruktan çağrılmalı.
public final class ProcessMonitor {
    private let gpuSampler = GPUSampler()
    private let myUID = getuid()
    private let myPID = getpid()
    public private(set) var lastGPUTotal: Double?

    public init() {}

    public func rawProcesses() -> [ProcRaw] {
        PSParser.parse(Shell.run("/bin/ps", PSParser.arguments).out).map { p in
            // ps bazı süreçlerde yalnız kısa adı verir; gerçek yol olmadan sınıflandırma yanılır.
            guard !p.path.hasPrefix("/"), let full = ProcInfo.path(of: p.pid) else { return p }
            return ProcRaw(pid: p.pid, ppid: p.ppid, uid: p.uid, rssKB: p.rssKB, cpu: p.cpu, path: full)
        }
        // Tarama sırasında kapanmış kısa ömürlü süreçleri (yolu çözülemeyen) listeye alma.
        .filter { $0.path.hasPrefix("/") || $0.pid == 0 || ProcessActions.isAlive($0.pid) }
    }

    public func snapshot(apps: [AppInfo]) -> ProcessSnapshot {
        let procs = rawProcesses()
        let gpu = gpuSampler.sample()
        lastGPUTotal = gpu.total
        let uid = myUID
        return Grouper.group(
            procs: procs, apps: apps,
            memory: { p in
                if p.uid == uid, let f = ProcInfo.footprint(of: p.pid) { return f }
                return p.rssKB * 1024
            },
            gpu: gpu.perPID, myUID: uid, myPID: myPID,
            displayName: { FileManager.default.displayName(atPath: $0) })
    }
}
