import AppKit
import GozcuCore

extension Store {
    // MARK: Süreç eylemleri

    func requestClose(_ g: ProcGroup) {
        guard mayClose(g) else { return }
        switch g.kind {
        case .app:
            if let pid = g.appPID, let app = NSRunningApplication(processIdentifier: pid), app.terminate() {
                show("\(g.name) kapatılıyor…")
                after(1) { self.refreshProcesses() }
                after(5) {
                    if self.snapshot.apps.contains(where: { $0.id == g.id }) {
                        self.show("\(g.name) hâlâ açık (kaydetme sorusu bekliyor olabilir). Sağ tık → Zorla Kapat.", .warn)
                    }
                }
            } else {
                requestForceClose(g)
            }
        case .installed where !g.needsAdmin:
            terminate(g, force: false)
        default:
            let msg = g.kind == .system
                ? "Bu bir macOS sistem süreci. Kapatmak bazı özellikleri geçici olarak durdurabilir; çoğu kendiliğinden yeniden başlar."
                : "Bu süreç yönetici (root) olarak çalışıyor."
            confirm = Confirm(
                title: "“\(g.name)” kapatılsın mı?",
                message: msg + (g.needsAdmin ? " Mac parolanız istenecek." : ""),
                action: "Kapat", destructive: false) { [weak self] in self?.terminate(g, force: false) }
        }
    }

    func requestForceClose(_ g: ProcGroup) {
        guard mayClose(g) else { return }
        confirm = Confirm(
            title: "“\(g.name)” zorla kapatılsın mı?",
            message: "Kaydedilmemiş değişiklikler kaybolur." + (g.needsAdmin ? " Mac parolanız istenecek." : ""),
            action: "Zorla Kapat", destructive: true) { [weak self] in self?.terminate(g, force: true) }
    }

    private func mayClose(_ group: ProcGroup) -> Bool {
        guard !group.protected else {
            show("\(group.name) macOS'un çekirdek parçası; kapatılamaz.", .warn)
            return false
        }
        return true
    }

    private func terminate(_ g: ProcGroup, force: Bool) {
        busy.insert(g.id)
        DispatchQueue.global(qos: .userInitiated).async {
            let outcome = ProcessActions().terminate(
                pids: g.pids, force: force, protected: g.protected, name: g.name
            )
            DispatchQueue.main.async {
                self.busy.remove(g.id)
                self.report(outcome, success: "\(g.name) kapatıldı.")
                self.after(0.6) { self.refreshProcesses() }
                guard outcome.isOK, g.kind != .app else { return }
                // launchd'nin KeepAlive ile geri getirdiği süreçleri dürüstçe bildir.
                self.after(3.2) {
                    let all = self.snapshot.installed + self.snapshot.system
                    if let again = all.first(where: { $0.id == g.id }),
                       Set(again.pids).isDisjoint(with: g.pids) {
                        self.show("\(g.name) kendiliğinden yeniden başladı. Kalıcı durdurmak için Sistem sekmesinde başlangıç kaydını engelleyin.", .warn)
                    }
                }
            }
        }
    }

    func reveal(_ g: ProcGroup) {
        guard !g.path.isEmpty else { return }
        NSWorkspace.shared.selectFile(g.path, inFileViewerRootedAtPath: "")
    }

    private func after(_ s: TimeInterval, _ block: @escaping () -> Void) {
        DispatchQueue.main.asyncAfter(deadline: .now() + s, execute: block)
    }

    // MARK: Sistem eylemleri

    func perform(_ action: SysAction, on item: SystemItem) {
        switch action {
        case .reveal:
            switch item.payload {
            case .launch(let li): NSWorkspace.shared.selectFile(li.plistPath, inFileViewerRootedAtPath: "")
            case .hosts: NSWorkspace.shared.selectFile("/etc/hosts", inFileViewerRootedAtPath: "")
            case .resolverFile(let p): NSWorkspace.shared.selectFile(p, inFileViewerRootedAtPath: "")
            default: break
            }
        case .openSettings:
            let pane: String
            switch item.payload {
            case .sysext: pane = "com.apple.LoginItems-Settings.extension"
            default: pane = "com.apple.Network-Settings.extension"
            }
            if let url = URL(string: "x-apple.systempreferences:" + pane) { NSWorkspace.shared.open(url) }
        case .remove:
            guard case .launch(let li) = item.payload else { return }
            confirm = Confirm(
                title: "“\(li.label)” kaldırılsın mı?",
                message: "Servis durdurulur ve başlangıç kaydı kaldırılır. Programın kendisi silinmez; Kaldırılanlar bölümünden geri alabilirsiniz."
                    + (li.domain.needsAdmin ? " Mac parolanız istenecek." : ""),
                action: "Kaldır", destructive: true) { [weak self] in
                    self?.runSystemAction(item.id, success: "\(li.label) kaldırıldı — Kaldırılanlar'dan geri alınabilir.") {
                        $0.remove(li)
                    }
                }
        case .acknowledge:
            runSystemAction(item.id, success: "İzin verildi: \(item.title)") { $0.acknowledge(item); return .ok }
        case .allow:
            guard case .launch(let li) = item.payload else { return }
            runSystemAction(item.id, success: "\(li.label) yeniden etkin.") { $0.allow(li) }
        case .block:
            guard case .launch(let li) = item.payload else { return }
            runSystemAction(item.id, success: "\(li.label) durduruldu ve engellendi.") { $0.block(li) }
        case .resetDNS:
            guard case .dns(let service, let servers) = item.payload else { return }
            runSystemAction(item.id, success: "\(service) DNS'i otomatiğe döndü — Kaldırılanlar'dan geri alınabilir.") {
                $0.resetDNS(service: service, servers: servers)
            }
        case .proxyOff:
            runSystemAction(item.id, success: "Vekil sunucu kapatıldı.") { $0.disableProxy(services: $0.networkServices()) }
        case .vpnDisconnect:
            guard case .vpn(let v) = item.payload else { return }
            runSystemAction(item.id, success: "\(v.name) bağlantısı kesildi.") { $0.disconnectVPN(v) }
        }
    }

    func restore(_ rec: RemovedRecord) {
        runSystemAction("geri:" + rec.id, success: "\(rec.title) geri yüklendi.") { $0.restore(rec) }
    }

    func applyDNS(_ service: String, servers: [String]) {
        runSystemAction("dns-tercihi", success: service + " DNS ayarı doğrulandı.") { $0.changeDNS(service: service, servers: servers) }
    }
}
