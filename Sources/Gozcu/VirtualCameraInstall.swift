import AppKit
import Foundation

enum VirtualCameraInstall {
    static let bundleID = "com.splitcamera.SplitCam"

    static var installed: URL? {
        NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleID)
    }

    @MainActor
    static func stopForConfiguration() async throws {
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: bundleID)
        guard !running.isEmpty else { return }
        for app in running where !app.isTerminated {
            guard app.terminate() else { throw Failure("SplitCam kapatılamadı. Mevcut sahneye dokunulmadı.") }
        }
        for _ in 0..<40 {
            if running.allSatisfy(\.isTerminated) { return }
            try await Task.sleep(for: .milliseconds(200))
        }
        throw Failure("SplitCam kapanmadı. Mevcut sahneye dokunulmadı.")
    }

    static func installRetryingDownload() async throws -> URL {
        for attempt in 0..<3 {
            do { return try await install() }
            catch let error as URLError where attempt < 2 &&
                [.timedOut, .networkConnectionLost, .cannotConnectToHost].contains(error.code) {
                try await Task.sleep(for: .seconds(attempt + 1))
            }
        }
        throw Failure("SplitCam indirmesi tamamlanamadı.")
    }

    /// Kurulumu çalışan ve imzası doğrulanmış bir SplitCam varsa ona dokunmadan tamamlar.
    static func install() async throws -> URL {
        let installer = VideoProfile.preset.macInstaller
        let (download, response) = try await URLSession.shared.download(from: installer)
        let diskImage = FileManager.default.temporaryDirectory
            .appendingPathComponent("SplitCam-\(UUID().uuidString).dmg")
        defer { try? FileManager.default.removeItem(at: diskImage) }
        defer { try? FileManager.default.removeItem(at: download) }
        guard let http = response as? HTTPURLResponse, http.statusCode == 200,
              http.url?.scheme == "https", http.url?.host == installer.host else {
            throw Failure("SplitCam indirme adresi doğrulanamadı.")
        }
        try FileManager.default.moveItem(at: download, to: diskImage)
        let mount = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: mount, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: mount) }
        try run("/usr/bin/hdiutil", ["attach", "-readonly", "-nobrowse", "-mountpoint", mount.path, diskImage.path])
        defer { try? run("/usr/bin/hdiutil", ["detach", mount.path]) }

        let source = mount.appendingPathComponent("SplitCam.app")
        try run("/usr/bin/codesign", ["--verify", "--deep", "--strict", "-R",
            #"=anchor apple generic and identifier "com.splitcamera.SplitCam" and certificate leaf[subject.OU] = "QRBUBRN5RF""#,
            source.path])
        try run("/usr/sbin/spctl", ["--assess", "--type", "execute", source.path])

        let applications = URL(fileURLWithPath: "/Applications", isDirectory: true)
        let target = applications.appendingPathComponent("SplitCam.app")
        guard !FileManager.default.fileExists(atPath: target.path) else { return target }
        let staged = applications.appendingPathComponent(".SplitCam-\(UUID().uuidString).app")
        defer { try? FileManager.default.removeItem(at: staged) }
        try FileManager.default.copyItem(at: source, to: staged)
        try FileManager.default.moveItem(at: staged, to: target)
        return target
    }

    private static func run(_ executable: String, _ arguments: [String]) throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments
        let output = Pipe()
        process.standardOutput = output
        process.standardError = output
        try process.run()
        let data = output.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw Failure(String(decoding: data.suffix(800), as: UTF8.self))
        }
    }

    struct Failure: LocalizedError {
        let errorDescription: String?
        init(_ message: String) { errorDescription = message }
    }
}
