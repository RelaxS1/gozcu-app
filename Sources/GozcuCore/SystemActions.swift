import Darwin
import Foundation

/// "Sistem" sekmesindeki eylemler. Her yıkıcı eylemin geri alma yolu vardır:
/// engelle ↔ izin ver, kaldır ↔ geri al, DNS sıfırla ↔ geri al.
public final class SystemActions {
    let runner: CommandRunner
    let store: StateStore
    let uid: UInt32
    let launchctl = "/bin/launchctl"
    let networksetup = "/usr/sbin/networksetup"

    public init(runner: CommandRunner = SystemCommandRunner(), store: StateStore, uid: UInt32 = getuid()) {
        self.runner = runner
        self.store = store
        self.uid = uid
    }

    public func acknowledge(_ item: SystemItem) {
        store.acknowledge([item.id])
    }

    // MARK: Başlangıç öğeleri

    /// Durdur ve bir daha başlamasını engelle.
    public func block(_ li: LaunchItem) -> ActionOutcome {
        let t = li.domain.target(uid: uid) + "/" + li.label
        let admin = li.domain == .system
        let r = runner.run(
            [Cmd(launchctl, ["bootout", t]), Cmd(launchctl, ["disable", t])],
            admin: admin, prompt: "Gözcü, “\(li.label)” servisini engellemek için yönetici izni istiyor.")
        return ActionOutcome.from(r, admin: admin)
    }

    /// Engeli kaldır ve yeniden yükle.
    public func allow(_ li: LaunchItem) -> ActionOutcome {
        let domain = li.domain.target(uid: uid)
        let admin = li.domain == .system
        // Tek yönetici penceresi. Zaten yüklüyse bootstrap "5: Input/output error" döner;
        // bu yüzden başarı, çıkış koduna değil engelin gerçekten kalkmış olmasına bakılarak ölçülür.
        let r = runner.run(
            [Cmd(launchctl, ["enable", domain + "/" + li.label]),
             Cmd(launchctl, ["bootstrap", domain, li.plistPath])],
            admin: admin, prompt: "Gözcü, “\(li.label)” servisine izin vermek için yönetici izni istiyor.")
        if admin, r.err.contains("-128") { return .cancelled }
        let check = runner.run([Cmd(launchctl, ["print-disabled", domain])], admin: false, prompt: "")
        if Parsers.disabledServices(check.out)[li.label] == true {
            return .failed("Engel kaldırılamadı.")
        }
        return .ok
    }

    /// Başlangıç kaydını (plist) Gözcü'nün karantina klasörüne taşır. Programın kendisi silinmez.
    public func remove(_ li: LaunchItem) -> ActionOutcome {
        let fm = FileManager.default
        let dir = store.removedDirectory
        do {
            try fm.createDirectory(at: dir, withIntermediateDirectories: true)
        } catch {
            return .failed("Karantina klasörü açılamadı: \(error.localizedDescription)")
        }
        let id = UUID().uuidString
        let name = (li.plistPath as NSString).lastPathComponent
        let dest = dir.appendingPathComponent("\(id.prefix(8))-\(name)").path
        let target = li.domain.target(uid: uid) + "/" + li.label
        let admin = li.domain.needsAdmin
        let r = runner.run(
            [Cmd(launchctl, ["bootout", target]), Cmd("/bin/mv", ["-n", li.plistPath, dest])],
            admin: admin, prompt: "Gözcü, “\(li.label)” başlangıç kaydını kaldırmak için yönetici izni istiyor.")
        guard fm.fileExists(atPath: dest), !fm.fileExists(atPath: li.plistPath) else {
            let o = ActionOutcome.from(r, admin: admin)
            return o.isOK ? .failed("Dosya taşınamadı.") : o
        }
        store.addRemoved(RemovedRecord(
            id: id, kind: .launch, title: li.label, date: Date(), label: li.label,
            originalPath: li.plistPath, storedPath: dest, domain: li.domain))
        return .ok
    }

    public func restore(_ rec: RemovedRecord) -> ActionOutcome {
        switch rec.kind {
        case .dns:
            guard let svc = rec.service, let servers = rec.servers else {
                return .failed("Kayıt eksik.")
            }
            let o = setDNS(service: svc, servers: servers)
            if o.isOK { store.dropRemoved(id: rec.id) }
            return o
        case .launch:
            guard let orig = rec.originalPath, let stored = rec.storedPath,
                  let label = rec.label, let domain = rec.domain else { return .failed("Kayıt eksik.") }
            let fm = FileManager.default
            guard fm.fileExists(atPath: stored) else {
                store.dropRemoved(id: rec.id)
                return .failed("Saklanan dosya bulunamadı; kayıt listeden çıkarıldı.")
            }
            guard !fm.fileExists(atPath: orig) else {
                return .refused("Aynı konumda yeni bir kayıt var; üzerine yazılmadı.")
            }
            let target = domain.target(uid: uid)
            let admin = domain.needsAdmin
            let r = runner.run(
                [Cmd("/bin/mv", ["-n", stored, orig]),
                 Cmd(launchctl, ["enable", target + "/" + label]),
                 Cmd(launchctl, ["bootstrap", target, orig])],
                admin: admin, prompt: "Gözcü, “\(label)” başlangıç kaydını geri yüklemek için yönetici izni istiyor.")
            guard fm.fileExists(atPath: orig) else {
                let o = ActionOutcome.from(r, admin: admin)
                return o.isOK ? .failed("Dosya geri taşınamadı.") : o
            }
            store.dropRemoved(id: rec.id)
            return .ok
        }
    }

    // MARK: Ağ

    func setDNS(service: String, servers: [String]) -> ActionOutcome {
        let args = ["-setdnsservers", service] + (servers.isEmpty ? ["empty"] : servers)
        let cmd = Cmd(networksetup, args)
        var r = runner.run([cmd], admin: false, prompt: "")
        // networksetup yetki hatasında bile 0 dönebilir; metne de bak.
        let denied = !r.ok || (r.out + r.err).lowercased().contains("requires admin")
            || (r.out + r.err).contains("** Error")
        if denied {
            r = runner.run([cmd], admin: true,
                           prompt: "Gözcü, “\(service)” DNS ayarını değiştirmek için yönetici izni istiyor.")
            return ActionOutcome.from(r, admin: true)
        }
        return .ok
    }

    public func changeDNS(service: String, servers: [String]) -> ActionOutcome {
        guard networkServices().contains(service), servers.allSatisfy(Parsers.isAddress) else {
            return .refused("Geçerli bir ağ servisi ve DNS sağlayıcısı seçin.")
        }
        func read() -> [String]? {
            let result = runner.run([Cmd(networksetup, ["-getdnsservers", service])], admin: false, prompt: "")
            guard result.ok else { return nil }
            if result.out.hasPrefix("There aren't any DNS Servers set on ") { return [] }
            let values = result.out.split(separator: "\n").map(String.init)
            return !values.isEmpty && values.allSatisfy(Parsers.isAddress) ? values : nil
        }
        guard let old = read() else { return .failed("Mevcut DNS ayarı okunamadı.") }
        if old == servers { return .ok }
        let outcome = setDNS(service: service, servers: servers)
        guard outcome.isOK else { return outcome }
        store.addRemoved(RemovedRecord(id: UUID().uuidString, kind: .dns, title: "DNS · " + service,
                                       date: Date(), service: service, servers: old))
        guard read() == servers else { return .failed("Yeni DNS doğrulanamadı. Sistem sekmesinden eski ayarı geri alabilirsiniz.") }
        return .ok
    }

    /// Elle girilmiş DNS'i siler (otomatik/DHCP'ye döner). Eski değer geri alınabilir.
    public func resetDNS(service: String, servers: [String]) -> ActionOutcome {
        guard !service.isEmpty else {
            return .refused("Bu DNS bir yazılım tarafından atanmış; kaynağını (VPN/uzantı) kapatın.")
        }
        let o = setDNS(service: service, servers: [])
        if o.isOK {
            store.addRemoved(RemovedRecord(
                id: UUID().uuidString, kind: .dns, title: "DNS · \(service)", date: Date(),
                service: service, servers: servers))
        }
        return o
    }

    public func disableProxy(services: [String]) -> ActionOutcome {
        var cmds: [Cmd] = []
        for s in services {
            cmds.append(Cmd(networksetup, ["-setwebproxystate", s, "off"]))
            cmds.append(Cmd(networksetup, ["-setsecurewebproxystate", s, "off"]))
            cmds.append(Cmd(networksetup, ["-setsocksfirewallproxystate", s, "off"]))
            cmds.append(Cmd(networksetup, ["-setautoproxystate", s, "off"]))
        }
        guard !cmds.isEmpty else { return .failed("Ağ servisi bulunamadı.") }
        let r = runner.run(cmds, admin: false, prompt: "")
        if r.ok, !(r.out + r.err).contains("** Error") { return .ok }
        let again = runner.run(cmds, admin: true,
                               prompt: "Gözcü, vekil sunucuyu kapatmak için yönetici izni istiyor.")
        return ActionOutcome.from(again, admin: true)
    }

    public func networkServices() -> [String] {
        Parsers.services(runner.run([Cmd(networksetup, ["-listallnetworkservices"])],
                                    admin: false, prompt: "").out)
    }

    public func disconnectVPN(_ v: VPNConfig) -> ActionOutcome {
        let r = runner.run([Cmd("/usr/sbin/scutil", ["--nc", "stop", v.id])], admin: false, prompt: "")
        return ActionOutcome.from(r, admin: false)
    }
}
