import Foundation

public struct ShellResult: Equatable {
    public let status: Int32
    public let out: String
    public let err: String
    public var ok: Bool { status == 0 }

    public init(status: Int32, out: String = "", err: String = "") {
        self.status = status
        self.out = out
        self.err = err
    }
}

/// Tek bir komut: çalıştırılabilir dosya + argümanlar. Kabuk yorumlaması YOK;
/// yönetici yolunda `quoted` ile tek tırnaklanarak birleştirilir.
public struct Cmd: Equatable {
    public let exe: String
    public let args: [String]

    public init(_ exe: String, _ args: [String]) {
        self.exe = exe
        self.args = args
    }

    public var quoted: String {
        ([exe] + args).map(Shell.shQuote).joined(separator: " ")
    }
}

private final class DataBox: @unchecked Sendable {
    var out = Data()
    var err = Data()
}

public enum Shell {
    /// Komutu kabuk olmadan çalıştırır. Çıktı UTF-8, ondalık ayırıcı nokta olsun diye
    /// yerel ayar sabitlenir (tr_TR'de `ps` %cpu'yu virgülle basar).
    public static func run(_ exe: String, _ args: [String], timeout: TimeInterval = 8) -> ShellResult {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = args
        var env = ProcessInfo.processInfo.environment
        env["LC_ALL"] = "en_US.UTF-8"
        p.environment = env
        let outPipe = Pipe()
        let errPipe = Pipe()
        p.standardOutput = outPipe
        p.standardError = errPipe
        p.standardInput = FileHandle.nullDevice
        do {
            try p.run()
        } catch {
            return ShellResult(status: -1, err: error.localizedDescription)
        }
        let box = DataBox()
        let group = DispatchGroup()
        group.enter()
        DispatchQueue.global(qos: .utility).async {
            box.out = outPipe.fileHandleForReading.readDataToEndOfFile()
            group.leave()
        }
        group.enter()
        DispatchQueue.global(qos: .utility).async {
            box.err = errPipe.fileHandleForReading.readDataToEndOfFile()
            group.leave()
        }
        let killer = DispatchWorkItem { if p.isRunning { p.terminate() } }
        DispatchQueue.global().asyncAfter(deadline: .now() + timeout, execute: killer)
        p.waitUntilExit()
        killer.cancel()
        group.wait()
        return ShellResult(
            status: p.terminationStatus,
            out: String(decoding: box.out, as: UTF8.self),
            err: String(decoding: box.err, as: UTF8.self)
        )
    }

    /// POSIX kabuğu için güvenli tek tırnaklama. Kök yetkisiyle çalışan komutlara
    /// diskteki plist'lerden gelen (güvenilmez) etiket/yol girdiği için zorunlu.
    public static func shQuote(_ s: String) -> String {
        "'" + s.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    /// AppleScript dize sabiti.
    public static func appleScriptString(_ s: String) -> String {
        "\"" + s.replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: "\"", with: "\\\"") + "\""
    }
}

/// Komut dizisi çalıştırıcı. Dönen sonuç SON komutun sonucudur (öncekiler
/// "zaten yüklü değil" gibi zararsız nedenlerle başarısız olabilir).
public protocol CommandRunner {
    func run(_ cmds: [Cmd], admin: Bool, prompt: String) -> ShellResult
}

public struct SystemCommandRunner: CommandRunner {
    public init() {}

    public func run(_ cmds: [Cmd], admin: Bool, prompt: String) -> ShellResult {
        guard !cmds.isEmpty else { return ShellResult(status: 0) }
        if admin {
            // macOS'un standart yönetici parolası penceresi; parola Gözcü'ye hiç ulaşmaz.
            let script = cmds.map(\.quoted).joined(separator: "; ")
            let apple = "do shell script \(Shell.appleScriptString(script)) with prompt "
                + "\(Shell.appleScriptString(prompt)) with administrator privileges"
            return Shell.run("/usr/bin/osascript", ["-e", apple], timeout: 300)
        }
        var last = ShellResult(status: 0)
        for c in cmds {
            last = Shell.run(c.exe, c.args)
        }
        return last
    }
}

public enum ActionOutcome: Equatable {
    case ok
    case cancelled
    case notFound
    case refused(String)
    case failed(String)

    public var isOK: Bool { self == .ok }

    /// Yönetici penceresinde "Vazgeç" → osascript hata -128.
    public static func from(_ r: ShellResult, admin: Bool) -> ActionOutcome {
        if r.ok { return .ok }
        if admin && r.err.contains("-128") { return .cancelled }
        let msg = (r.err.isEmpty ? r.out : r.err).trimmingCharacters(in: .whitespacesAndNewlines)
        return .failed(msg.isEmpty ? "çıkış kodu \(r.status)" : String(msg.prefix(160)))
    }
}
