import AppKit
import ApplicationServices
import SwiftUI

@MainActor
final class GozcuPermissions: ObservableObject {
    enum Permission: CaseIterable, Hashable {
        case accessibility
        case screenRecording

        var title: String {
            switch self {
            case .accessibility: return "Erişilebilirlik"
            case .screenRecording: return "Ekran Kaydı"
            }
        }

        var purpose: String {
            switch self {
            case .accessibility: return "Sohbet okuma, kısayollar, Hazır Yanıtlar, OtoTıklayıcı ve yazı çevirisi"
            case .screenRecording: return "Ekran Çeviri"
            }
        }

        var settingsURL: URL? {
            let path = self == .accessibility ? "Privacy_Accessibility" : "Privacy_ScreenCapture"
            return URL(string: "x-apple.systempreferences:com.apple.preference.security?\(path)")
        }
    }

    @Published private(set) var accessibilityGranted = false
    @Published private(set) var screenRecordingGranted = false
    @Published private(set) var inputConnected = false

    private var prompted = Set<Permission>()
    private var timer: Timer?
    private var observer: NSObjectProtocol?
    var onAccessibilityRefresh: ((Bool) -> Void)?
    var onRequirementChange: (() -> Void)?

    var missing: [Permission] { Permission.allCases.filter { !isGranted($0) } }
    var applicationURL: URL { Bundle.main.bundleURL }

    func revealApplication() {
        NSWorkspace.shared.activateFileViewerSelecting([applicationURL])
    }

    /// macOS ekran kaydı onayını çalışan sürece bazen yeniden açılana kadar yansıtmaz.
    func restart() throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/sh")
        process.arguments = ["-c", #"""
            tries=0
            while kill -0 "$1" 2>/dev/null; do
                tries=$((tries+1))
                [ "$tries" -lt 100 ] || exit 1
                /bin/sleep 0.1
            done
            exec /usr/bin/open "$2"
            """#, "gozcu-yeniden-baslat", String(getpid()), applicationURL.path]
        try process.run()
        NSApp.terminate(nil)
    }

    func start() {
        refresh()
        guard timer == nil else { return }
        let timer = Timer(timeInterval: 2, repeats: true) { [weak self] timer in
            MainActor.assumeIsolated {
                guard let self else { timer.invalidate(); return }
                if self.onRequirementChange != nil { self.refresh() }
                else { self.refreshAccessibility() }
            }
        }
        timer.tolerance = 0.4
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
        observer = NotificationCenter.default.addObserver(
            forName: NSApplication.didBecomeActiveNotification, object: NSApp, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.refresh() }
        }
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        if let observer { NotificationCenter.default.removeObserver(observer) }
        observer = nil
    }

    func refreshAccessibility() {
        let trusted = AXIsProcessTrusted()
        if accessibilityGranted != trusted {
            accessibilityGranted = trusted
            onRequirementChange?()
        }
        onAccessibilityRefresh?(trusted)
    }

    func refresh() {
        refreshAccessibility()
        refreshScreenRecording()
    }

    func refreshScreenRecording() {
        let trusted = CGPreflightScreenCaptureAccess()
        if screenRecordingGranted != trusted {
            screenRecordingGranted = trusted
            onRequirementChange?()
        }
    }

    func setInputConnected(_ connected: Bool) {
        if inputConnected != connected { inputConnected = connected }
    }

    func isGranted(_ permission: Permission) -> Bool {
        switch permission {
        case .accessibility: return accessibilityGranted
        case .screenRecording: return screenRecordingGranted
        }
    }

    func openSettings(for permission: Permission) {
        if let url = permission.settingsURL { NSWorkspace.shared.open(url) }
    }

    func request(_ permission: Permission) {
        refresh()
        guard !isGranted(permission), prompted.insert(permission).inserted else {
            openSettings(for: permission)
            return
        }

        switch permission {
        case .accessibility:
            let key = kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String
            _ = AXIsProcessTrustedWithOptions([key: true] as CFDictionary)
        case .screenRecording:
            _ = CGRequestScreenCaptureAccess()
        }
    }
}

struct PermissionApplicationRow: View {
    let permissions: GozcuPermissions
    var body: some View {
        HStack(spacing: 8) {
            Text(permissions.applicationURL.path)
                .font(.system(.caption, design: .monospaced))
                .foregroundStyle(.secondary)
                .lineLimit(2)
                .truncationMode(.middle)
                .textSelection(.enabled)
                .help("Sistem Ayarları’nda izin verilecek Gözcü kopyası")
            Spacer(minLength: 0)
            Button("Finder’da göster") { permissions.revealApplication() }
        }
    }
}

struct PermissionsView: View {
    @ObservedObject var permissions: GozcuPermissions
    @State private var restartError: String?

    var body: some View {
        Form {
            Section("İzin verilecek uygulama") {
                PermissionApplicationRow(permissions: permissions)
                if !permissions.missing.isEmpty {
                    Button("Gözcü’yü yeniden aç") {
                        do { try permissions.restart() }
                        catch { restartError = error.localizedDescription }
                    }
                }
                if let restartError { Text(restartError).foregroundStyle(.secondary) }
            }
            ForEach(GozcuPermissions.Permission.allCases, id: \.self) { permission in
                Section(permission.title) {
                    LabeledContent(permission.purpose) {
                        Text(permissions.isGranted(permission) ? "İzin var" : "İzin gerekli")
                            .foregroundStyle(.secondary)
                    }
                    if permission == .accessibility, permissions.accessibilityGranted, !permissions.inputConnected {
                        Text("Klavye ve fare dinleyicisi henüz bağlanamadı.")
                            .foregroundStyle(.secondary)
                    }
                    HStack {
                        if !permissions.isGranted(permission) {
                            Button("İzin İste") { permissions.request(permission) }
                        }
                        Button("Sistem Ayarları…") { permissions.openSettings(for: permission) }
                    }
                }
            }
        }
        .formStyle(.grouped)
        .onAppear { permissions.refresh() }
    }
}
