import AppKit
import GozcuCore

/// `Gozcu --akis-sinamasi`: arayüzün arkasındaki akışı (Store) gerçek süreçlerle,
/// pencere açmadan ve fare/klavye taklidi olmadan sınar. Düğmenin çağırdığı
/// işlevlerin aynısı çağrılır. Başarısızlıkta exit 1.
enum FlowTest {
    static var passed = 0
    static var failed = 0

    static func check(_ ok: Bool, _ what: String) {
        if ok {
            passed += 1
            print("  ✓ \(what)")
        } else {
            failed += 1
            print("  ✗ BAŞARISIZ: \(what)")
        }
    }

    static func spin(_ seconds: TimeInterval) {
        RunLoop.main.run(until: Date().addingTimeInterval(seconds))
    }

    /// launchd'ye devredilen (ppid 1) bağımsız bir kurban süreç başlatır.
    static func spawnOrphan() -> Int32? {
        let r = Shell.run("/bin/sh", ["-c", "/bin/sleep 600 >/dev/null 2>&1 & echo $!"])
        return Int32(r.out.trimmingCharacters(in: .whitespacesAndNewlines))
    }

    static func run() -> Never {
        NSApplication.shared.setActivationPolicy(.prohibited)
        let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-akis-\(getpid())")
        let store = Store(stateStore: StateStore(directory: tmp))
        print("• Arayüz akışı (Store) — gerçek süreçlerle")

        guard let victim = spawnOrphan(), ProcessActions.isAlive(victim) else {
            print("  ✗ kurban süreç başlatılamadı")
            exit(1)
        }
        spin(0.3)
        store.loadSynchronously()

        check(!store.snapshot.apps.isEmpty, "Uygulamalar sekmesi dolu (\(store.snapshot.apps.count) uygulama)")
        check(store.snapshot.apps.allSatisfy { !$0.pids.isEmpty && $0.memBytes > 0 }, "her uygulamanın süreci ve belleği var")
        check(store.stats.memTotal > 0 && store.stats.memUsed > 0, "bellek göstergesi dolu")
        check(store.systemScanned && !store.systemItems.isEmpty, "Sistem sekmesi dolu (\(store.systemItems.count) öğe)")

        // 1) ✕ düğmesi: kullanıcıya ait arka plan süreci onay sormadan kapanır
        let group = store.snapshot.installed.first { $0.pids.contains(victim) }
        check(group != nil, "kurban süreç Arka plan listesinde (\(group?.name ?? "-"))")
        if let group {
            check(group.kind == .installed && !group.needsAdmin && !group.protected, "sınıflandırma: yüklü, yöneticisiz, korumasız")
            store.requestClose(group)
            check(store.confirm == nil, "kullanıcı süreci için onay sorulmaz")
            spin(1.2)
            check(!ProcessActions.isAlive(victim), "✕ → süreç gerçekten kapandı (pid \(victim))")
            check(store.toast?.kind == .ok && store.toast?.text.contains("kapatıldı") == true, "başarı bildirimi: \(store.toast?.text ?? "-")")
            check(!store.busy.contains(group.id), "meşgul göstergesi temizlendi")
        }

        // 2) OLUMSUZ: çekirdek süreç reddedilir
        if let ws = store.snapshot.system.first(where: { $0.name == "WindowServer" }) {
            store.toast = nil
            store.requestClose(ws)
            store.requestForceClose(ws)
            spin(0.3)
            check(store.confirm == nil && store.toast?.kind == .warn, "WindowServer: kapatma reddedildi (\(store.toast?.text ?? "-"))")
            check(ws.pids.allSatisfy(ProcessActions.isAlive), "WindowServer ayakta")
        } else {
            check(false, "WindowServer listede yok")
        }

        // 3) Sistem süreci: önce onay kartı; Vazgeç → hiçbir şey olmaz
        if let sys = store.snapshot.system.first(where: { !$0.protected && $0.needsAdmin }) {
            store.requestClose(sys)
            check(store.confirm != nil && store.confirm?.message.contains("parola") == true, "root sistem süreci: onay kartı + parola uyarısı")
            store.confirm = nil
            spin(0.3)
            check(sys.pids.contains(where: ProcessActions.isAlive), "Vazgeç → süreç duruyor (\(sys.name))")
        }

        // 4) Zorla kapat: her zaman onay ister; onaylanınca SIGKILL
        if let v2 = spawnOrphan() {
            spin(0.3)
            store.loadSynchronously()
            if let g2 = store.snapshot.installed.first(where: { $0.pids.contains(v2) }) {
                store.requestForceClose(g2)
                check(store.confirm?.destructive == true, "zorla kapat: yıkıcı onay kartı")
                check(ProcessActions.isAlive(v2), "onaylanmadan süreç ölmez")
                let run = store.confirm?.run
                store.confirm = nil
                run?()
                spin(1.2)
                check(!ProcessActions.isAlive(v2), "onay → süreç zorla kapatıldı")
            } else {
                check(false, "ikinci kurban listede yok")
                kill(v2, SIGKILL)
            }
        }

        // 5) Sıralama ve arama
        store.sort = .memory
        let byMem = store.arranged(store.snapshot.system)
        check(zip(byMem, byMem.dropFirst()).allSatisfy { $0.memBytes >= $1.memBytes }, "RAM sıralaması azalan")
        store.sort = .cpu
        let byCPU = store.arranged(store.snapshot.system)
        check(zip(byCPU, byCPU.dropFirst()).allSatisfy { $0.cpu >= $1.cpu }, "CPU sıralaması azalan")
        store.query = "windowserver"
        check(store.arranged(store.snapshot.system).map(\.name) == ["WindowServer"], "arama büyük/küçük harf duyarsız")
        store.query = "böyle-bir-süreç-yok-xyz"
        check(store.arranged(store.snapshot.system).isEmpty && store.items(in: .startup).isEmpty, "OLUMSUZ: eşleşme yoksa boş liste")
        store.query = ""

        // 6) Sistem öğeleri: düğme eşlemesi + İzin ver (onaylama)
        for item in store.systemItems {
            let a = store.actions(for: item)
            switch item.payload {
            case .launch(let li):
                check(a.contains(.remove) && (a.contains(.block) || a.contains(.allow) || item.isNew),
                      "başlangıç öğesi düğmeleri: \(li.label) → \(a.map(\.title).joined(separator: ", "))")
            case .dns(let svc, _):
                check(a.contains(svc.isEmpty ? .openSettings : .resetDNS), "DNS düğmesi: \(item.title) → \(a.map(\.title).joined(separator: ", "))")
            case .vpn, .sysext:
                check(!a.isEmpty, "\(item.title) → \(a.map(\.title).joined(separator: ", "))")
            default:
                check(!a.isEmpty, "\(item.title) düğmesi var")
            }
        }
        if let i = store.systemItems.firstIndex(where: { $0.section == .startup }) {
            // Geçici depoda "onaylanmamış" duruma getir, sonra İzin ver düğmesinin yolunu çalıştır.
            var item = store.systemItems[i]
            item.isNew = true
            check(store.actions(for: item).first == .acknowledge, "YENİ öğede ilk düğme İzin ver")
            store.perform(.acknowledge, on: item)
            spin(2.5)
            check(store.systemItems.first { $0.id == item.id }?.isNew == false, "İzin ver → YENİ işareti yok")
            check(store.toast?.text.hasPrefix("İzin verildi") == true, "onay bildirimi")
        }

        store.setVisible(true, owner: "panel")
        store.setVisible(true, owner: "hub")
        store.setVisible(false, owner: "panel")
        check(store.visible, "panel kapanınca açık hub için süreç taraması sürer")
        store.setVisible(false, owner: "hub")
        check(!store.visible, "son görünür yüzey kapanınca sık süreç taraması durur")

        try? FileManager.default.removeItem(at: tmp)
        print("\n\(failed == 0 ? "GEÇTİ" : "KALDI"): \(passed) akış kontrolü geçti, \(failed) başarısız")
        exit(failed == 0 ? 0 : 1)
    }
}
