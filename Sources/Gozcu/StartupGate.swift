import AppKit
import SwiftUI

/// Araçlar ve arka plan işleri başlamadan önce yalnızca sürüm ve uygulama izinlerini doğrular.
@MainActor
final class StartupGate: NSObject, ObservableObject, NSWindowDelegate {
    let permissions: GozcuPermissions
    let updater: Updater
    @Published private(set) var verification: Updater.Verification?
    @Published private(set) var installationError: String?
    @Published private(set) var restartError: String?

    /// Güncellemeden sonra ya da arka planda açıldı: kullanıcıya iş düşmedikçe pencere görünmez.
    private let quiet: Bool
    private var quietTries = 0
    private var onReady: (() -> Void)?
    private var checkTask: Task<Void, Never>?
    private var window: NSWindow?

    init(permissions: GozcuPermissions, updater: Updater, quiet: Bool = false, onReady: @escaping () -> Void) {
        self.quiet = quiet
        self.permissions = permissions
        self.updater = updater
        self.onReady = onReady
    }

    var visibleWindow: NSWindow? { window?.isVisible == true ? window : nil }

    func start() {
        guard updater.canInstall else {
            verification = .unavailable("Gözcü’nün paketlenmiş Mac sürümünü aç.")
            present()
            return
        }
        permissions.onRequirementChange = { [weak self] in self?.continueIfReady() }
        permissions.start()
        recheck()
        if !permissions.missing.isEmpty {
            present()
        } else if !quiet {
            // Hızlı, sorunsuz açılışta pencere parlamasın.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.65) { [weak self] in
                guard let self, self.onReady != nil, self.verification == nil else { return }
                self.present()
            }
        }
    }

    func recheck() {
        guard checkTask == nil, !updater.busy, updater.canInstall else { return }
        verification = nil
        installationError = nil
        permissions.refresh()
        checkTask = Task { [weak self, updater] in
            let result = await updater.verify()
            guard !Task.isCancelled, let self else { return }
            self.checkTask = nil
            self.verification = result
            self.continueIfReady()
            guard self.onReady != nil else { return }
            if case .updateRequired = result, updater.mayInstallQuietly, !Updater.gameRunning {
                // Zorunlu güncelleme düğme beklemez. Aynı sürüm kurulamadıysa düğme kalır.
                if !self.quiet { self.present() }
                self.installationError = await updater.installQuietly(hidden: self.quiet)
                self.present()
                return
            }
            if case .unavailable = result, self.quiet, self.visibleWindow == nil, self.permissions.missing.isEmpty, self.quietTries < 15 {
                // Oturum açılışında internet henüz gelmemiş olabilir: pencere açmadan yeniden denenir.
                self.quietTries += 1
                DispatchQueue.main.asyncAfter(deadline: .now() + 20) { [weak self] in
                    guard let self, self.onReady != nil else { return }
                    self.recheck()
                }
                return
            }
            self.present()
        }
    }

    func install() {
        guard case .updateRequired = verification, !updater.busy else { return }
        Task { [weak self] in
            guard let self else { return }
            self.installationError = nil
            self.installationError = await self.updater.install()
        }
    }

    func restart() {
        guard !updater.busy else { return }
        do { try permissions.restart() }
        catch { restartError = error.localizedDescription }
    }

    private func continueIfReady() {
        guard case .current = verification, permissions.missing.isEmpty, let onReady else { return }
        self.onReady = nil
        stop()
        onReady()
    }

    func present() {
        guard onReady != nil else { return }
        if window == nil {
            let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 560, height: 420),
                                  styleMask: [.titled, .closable],
                                  backing: .buffered, defer: false)
            window.title = "Gözcü"
            window.isReleasedWhenClosed = false
            window.delegate = self
            window.contentView = NSHostingView(rootView: StartupGateView(gate: self, permissions: permissions, updater: updater))
            window.center()
            self.window = window
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    func stop() {
        checkTask?.cancel()
        checkTask = nil
        permissions.onRequirementChange = nil
        window?.delegate = nil
        window?.orderOut(nil)
        window = nil
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if !updater.busy { NSApp.terminate(nil) }
        return false
    }
}

@MainActor
private struct StartupGateView: View {
    @ObservedObject var gate: StartupGate
    @ObservedObject var permissions: GozcuPermissions
    @ObservedObject var updater: Updater

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            VStack(alignment: .leading, spacing: 5) {
                Text("Açılış denetimi").font(.title.bold())
                Text("Gözcü’yü açmak için güncel sürüm ve gerekli izinler doğrulanmalı.")
                    .foregroundStyle(.secondary)
            }

            updateRow
            if updater.canInstall {
                PermissionApplicationRow(permissions: permissions)
                    .disabled(updater.busy)
                ForEach(GozcuPermissions.Permission.allCases, id: \.self) { permission in
                    let granted = permissions.isGranted(permission)
                    requirement(permission.title, detail: permission.purpose, verified: granted) {
                        if !granted {
                            Button("İzin ver") { permissions.request(permission) }
                                .disabled(updater.busy)
                        }
                    }
                }
                if !permissions.screenRecordingGranted {
                    HStack {
                        Text("Ekran Kaydı’nı zaten açtıysan bu Gözcü kopyasını yeniden başlat.")
                            .font(.callout).foregroundStyle(.secondary)
                        Spacer(minLength: 8)
                        Button("Yeniden başlat") { gate.restart() }.disabled(updater.busy)
                    }
                    if let restartError = gate.restartError {
                        Text(restartError).font(.caption).foregroundStyle(.secondary)
                    }
                }
            } else {
                Link("Mac paketini aç", destination: URL(string: "https://github.com/RelaxS1/gozcu-app/releases/latest")!)
            }

            HStack {
                Button("Çık") { NSApp.terminate(nil) }
                    .keyboardShortcut("q", modifiers: .command)
                    .disabled(updater.busy)
                Spacer()
                if updater.canInstall {
                    Button("Yeniden denetle") { gate.recheck() }
                        .disabled(updater.busy || gate.verification == nil)
                }
            }
        }
        .padding(26)
        .frame(minWidth: 560, maxWidth: 560, maxHeight: .infinity, alignment: .topLeading)
        .background(ToolboxStyle.canvas)
        .preferredColorScheme(.dark)
    }

    @ViewBuilder
    private var updateRow: some View {
        switch gate.verification {
        case nil:
            requirement("Güncelleme", detail: "Kararlı sürüm denetleniyor…", verified: nil) {
                ProgressView().controlSize(.small)
            }
        case .current:
            requirement("Güncelleme", detail: "Gözcü \(Updater.currentVersion) güncel.", verified: true) { EmptyView() }
        case .updateRequired(let release):
            requirement("Güncelleme",
                        detail: gate.installationError ?? (updater.busy ? "Gözcü \(release.version) kendiliğinden kuruluyor, birazdan yeniden açılacak."
                                                               : "Devam etmek için Gözcü \(release.version) sürümüne geç."),
                        verified: false) {
                Button(updater.busy ? "Güncelleniyor…" : "Güncelle") { gate.install() }
                    .buttonStyle(.borderedProminent)
                    .disabled(updater.busy)
            }
        case .unavailable(let problem):
            requirement("Güncelleme", detail: problem, verified: false) { EmptyView() }
        }
    }

    private func requirement<Control: View>(_ title: String, detail: String, verified: Bool?,
                                            @ViewBuilder control: () -> Control) -> some View {
        HStack(spacing: 12) {
            Image(systemName: verified == nil ? "clock" : verified == true ? "checkmark.circle.fill" : "exclamationmark.circle.fill")
                .foregroundStyle(verified == nil ? Color.secondary : verified == true ? .green : .orange)
                .frame(width: 16)
                .accessibilityLabel(verified == nil ? "Denetleniyor" : verified == true ? "Doğrulandı" : "Gerekli")
            VStack(alignment: .leading, spacing: 3) {
                Text(title).fontWeight(.semibold)
                Text(detail).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
            control().fixedSize()
        }
        .padding(12)
        .background(Theme.cardFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
        .overlay(RoundedRectangle(cornerRadius: Theme.smallCorner).strokeBorder(Theme.cardStroke))
    }
}
