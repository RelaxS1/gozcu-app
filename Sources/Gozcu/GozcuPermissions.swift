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

struct PermissionsView: View {
    @ObservedObject var permissions: GozcuPermissions

    var body: some View {
        Form {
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
