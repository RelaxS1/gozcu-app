import Darwin
import Foundation

public struct ProcessActions {
    let runner: CommandRunner
    let myPID: Int32

    public init(runner: CommandRunner = SystemCommandRunner(), myPID: Int32 = getpid()) {
        self.runner = runner
        self.myPID = myPID
    }

    /// Süreçleri sonlandırır. Önce doğrudan sinyal; başka kullanıcıya ait olanlar (EPERM)
    /// için tek bir yönetici penceresiyle `/bin/kill`.
    public func terminate(pids: [Int32], force: Bool, protected: Bool, name: String) -> ActionOutcome {
        if protected {
            return .refused("\(name) macOS'un çekirdek sürecidir; kapatılması oturumu düşürür.")
        }
        let targets = pids.filter { $0 > 1 && $0 != myPID }
        guard !targets.isEmpty else {
            return .refused("Bu süreç kapatılamaz.")
        }
        let sig = force ? SIGKILL : SIGTERM
        var killed = 0
        var needAdmin: [Int32] = []
        var lastError: Int32 = 0
        for pid in targets {
            if kill(pid, sig) == 0 {
                killed += 1
            } else if errno == EPERM {
                needAdmin.append(pid)
            } else if errno != ESRCH {
                lastError = errno
            }
        }
        if !needAdmin.isEmpty {
            let cmd = Cmd("/bin/kill", [force ? "-KILL" : "-TERM"] + needAdmin.map(String.init))
            let r = runner.run([cmd], admin: true,
                               prompt: "Gözcü, “\(name)” sürecini kapatmak için yönetici izni istiyor.")
            let outcome = ActionOutcome.from(r, admin: true)
            if outcome.isOK { killed += needAdmin.count } else if killed == 0 { return outcome }
        }
        if killed > 0 { return .ok }
        if lastError != 0 { return .failed(String(cString: strerror(lastError))) }
        return .notFound
    }

    public static func isAlive(_ pid: Int32) -> Bool {
        kill(pid, 0) == 0 || errno == EPERM
    }
}
