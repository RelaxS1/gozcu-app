import AppKit
import SwiftUI
import GozcuCore
import UniformTypeIdentifiers
import Combine
import AVKit
import AVFoundation

enum VideoProfile {
    static let preset = ToolboxCatalog.shared.virtualCamera
    static let outputFolder = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Application Support/Gozcu/Sanal Kamera/Videolar", isDirectory: true)
    static var ffmpeg: String? { ["/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg"]
        .first { FileManager.default.isExecutableFile(atPath: $0) } }
}

@MainActor
final class VirtualCameraConverter: ObservableObject {
    @Published private(set) var status = ""
    @Published private(set) var isWorking = false
    @Published private(set) var installed = false
    @Published private(set) var connected = false
    @Published private(set) var detectedFormat: String?
    @Published private(set) var installing = false
    @Published private(set) var setupStarted = false
    @Published private(set) var active: URL?
    @Published private(set) var assignments: [String: String] = [:]
    @Published var automatic = UserDefaults.standard.bool(forKey: "virtualCamera.automatic") {
        didSet {
            UserDefaults.standard.set(automatic, forKey: "virtualCamera.automatic")
            if automatic { syncAccount() } else { play(nil) }
        }
    }

    private let feed: VirtualCameraFeed
    private var process: Process?
    private weak var payda: PaydaBridge?
    private var observer: AnyCancellable?
    private var poll: Timer?
    private let probe = VirtualCameraProbe()
    private var probing = false
    private var requestedCameraAccess = false
    private var lastProbe = Date.distantPast
    private var nextReconnect = Date.distantPast
    private var reconnectAttempts = 0
    @Published private(set) var reconnecting = false
    @Published private(set) var cameraPermissionDenied = false

    init() {
        let key = "virtualCamera.feedToken"
        let token = UserDefaults.standard.string(forKey: key) ?? UUID().uuidString
        UserDefaults.standard.set(token, forKey: key)
        feed = VirtualCameraFeed(token: token)
        assignments = UserDefaults.standard.dictionary(forKey: "virtualCamera.assignments") as? [String: String] ?? [:]
    }

    var feedURL: URL { feed.url }

    func bind(_ payda: PaydaBridge) {
        self.payda = payda
        observer = payda.objectWillChange.sink { [weak self] in
            Task { @MainActor in
                guard let self, self.automatic else { return }
                self.syncAccount()
            }
        }
        if automatic || UserDefaults.standard.bool(forKey: "virtualCamera.configured") {
            setupStarted = true
            prepare()
        }
    }

    private func prepare() {
        installed = VirtualCameraInstall.installed != nil
        reconnectAttempts = 0
        nextReconnect = .distantPast
        if poll == nil {
            poll = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
                Task { @MainActor in self?.checkConnection() }
            }
        }
        checkConnection()
        if automatic { syncAccount() }
    }

    private func checkConnection() {
        feed.connected { [weak self] connected in
            Task { @MainActor in
                guard let self else { return }
                self.retryConnection(sourceConnected: connected)
                let camera = AVCaptureDevice.DiscoverySession(
                    deviceTypes: [.external], mediaType: .video, position: .unspecified
                ).devices.first { $0.localizedName.contains("SplitCam") && $0.localizedName.contains("Portrait") }
                let format = camera?.activeFormat
                let size = format.map { CMVideoFormatDescriptionGetDimensions($0.formatDescription) }
                let rate = format?.videoSupportedFrameRateRanges.first?.maxFrameRate
                let summary = size.map { "\($0.width) × \($0.height) · \(Int(rate ?? 0)) FPS" }
                if self.detectedFormat != summary { self.detectedFormat = summary }
                guard connected, size?.width == 720, size?.height == 1280, rate == 30,
                      let camera else {
                    if self.connected { self.connected = false }
                    return
                }
                guard !self.connected, !self.probing, Date().timeIntervalSince(self.lastProbe) >= 4 else { return }
                switch AVCaptureDevice.authorizationStatus(for: .video) {
                case .notDetermined:
                    guard !self.requestedCameraAccess else { return }
                    self.requestedCameraAccess = true
                    AVCaptureDevice.requestAccess(for: .video) { _ in }
                case .authorized:
                    if self.cameraPermissionDenied { self.cameraPermissionDenied = false }
                    self.probing = true
                    self.lastProbe = Date()
                    self.verifyFrame(deviceID: camera.uniqueID)
                default:
                    if !self.cameraPermissionDenied { self.cameraPermissionDenied = true }
                }
            }
        }
    }

    private func retryConnection(sourceConnected: Bool) {
        if sourceConnected {
            reconnectAttempts = 0
            if reconnecting { reconnecting = false }
            return
        }
        guard installed, reconnectAttempts < 3, Date() >= nextReconnect else { return }
        if !reconnecting { reconnecting = true }
        reconnectAttempts += 1
        nextReconnect = Date().addingTimeInterval(4)
        feed.start { [weak self] error in
            Task { @MainActor in
                guard let self, self.reconnectAttempts >= 3 else { return }
                self.status = "Kamera kaynağı başlatılamadı. \(error)"
            }
        }
        launch(hidden: true)
        if reconnectAttempts == 3 { reconnecting = false }
    }

    private func verifyFrame(deviceID: String) {
        probe.check(deviceID: deviceID) { [weak self] success in
            Task { @MainActor in
                guard let self else { return }
                self.probing = false
                guard success else { return }
                self.feed.connected { [weak self] connected in
                    Task { @MainActor in
                        guard let self, connected else { return }
                        self.connected = true
                        UserDefaults.standard.set(true, forKey: "virtualCamera.configured")
                        if !self.isWorking { self.status = "" }
                        self.hideCameraWindow()
                    }
                }
            }
        }
    }

    func install() {
        guard !installing else { return }
        setupStarted = true
        installing = true
        status = ""
        Task {
            defer { installing = false }
            do {
                if VirtualCameraInstall.installed == nil {
                    _ = try await VirtualCameraInstall.installRetryingDownload()
                }
                if let app = VirtualCameraInstall.installed, let bundle = Bundle(url: app),
                   let version = bundle.infoDictionary?["CFBundleShortVersionString"] as? String,
                   version == "1.23", FileManager.default.fileExists(atPath: SplitCamPortraitProfile.settingsFile.path) {
                    do {
                        try await VirtualCameraInstall.stopForConfiguration()
                        if try SplitCamPortraitProfile.apply(to: SplitCamPortraitProfile.settingsFile, version: version, feed: feedURL) == .applied {
                            status = "Kamera profili ve Gözcü kaynağı ayarlandı."
                        }
                    } catch {
                        status = "SplitCam profili otomatik hazırlanamadı. Mevcut ayarlar korunuyor."
                    }
                }
                prepare()
            } catch { status = "Sanal kamera kurulamadı. \(error.localizedDescription)" }
        }
    }

    private func hideCameraWindow() {
        NSRunningApplication.runningApplications(withBundleIdentifier: VirtualCameraInstall.bundleID)
            .filter { !$0.isHidden }
            .forEach { $0.hide() }
    }

    func openConnectionSettings() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(feedURL.absoluteString, forType: .string)
        launch(hidden: false)
    }

    private func launch(hidden: Bool) {
        guard let url = VirtualCameraInstall.installed else { return }
        if hidden, !NSRunningApplication.runningApplications(withBundleIdentifier: VirtualCameraInstall.bundleID).isEmpty {
            if connected { hideCameraWindow() }
            return
        }
        let config = NSWorkspace.OpenConfiguration()
        config.activates = !hidden
        config.hides = hidden
        NSWorkspace.shared.openApplication(at: url, configuration: config) { [weak self] _, error in
            if let error { Task { @MainActor in self?.status = error.localizedDescription } }
        }
    }

    func key(project: String, account: String) -> String {
        "\(project.utf8.count):\(project)\(account)"
    }

    func video(for key: String) -> URL? {
        guard let name = assignments[key], name == URL(fileURLWithPath: name).lastPathComponent else { return nil }
        let url = VideoProfile.outputFolder.appendingPathComponent(name)
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }

    func play(_ video: URL?, manual: Bool = false) {
        if manual, automatic { automatic = false }
        guard active != video else { return }
        active = video
        guard let video else { feed.setVideo(nil); return }
        let browserVideo = video.deletingPathExtension().appendingPathExtension("webm")
        guard FileManager.default.fileExists(atPath: browserVideo.path) else {
            feed.setVideo(nil)
            status = "Bu video eski biçimde kaydedilmiş. Kamera kopyasını hazırlamak için videoyu yeniden ekle."
            return
        }
        feed.setVideo(browserVideo)
    }

    private func syncAccount() {
        guard let payda, let config = payda.config,
              let account = payda.account(for: payda.liveCameraChat),
              config.accounts.contains(account) else { play(nil); return }
        play(video(for: key(project: config.id, account: account)))
    }

    func shutdown() {
        cancel()
        feed.stop()
        poll?.invalidate()
        poll = nil
    }

    func chooseVideo(for key: String) {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.movie, .video, .mpeg4Movie]
        panel.message = "SplitCam için dönüştürülecek videoyu seç."
        panel.begin { [weak self] result in
            if result == .OK, let url = panel.url { self?.convert(url, for: key) }
        }
    }

    func convert(_ input: URL, for key: String) {
        guard !isWorking, input.isFileURL else { return }
        guard let ffmpeg = VideoProfile.ffmpeg else {
            status = "FFmpeg bulunamadı. Homebrew ile brew install ffmpeg komutunu çalıştır."
            return
        }

        let folder = VideoProfile.outputFolder
        let temporary = folder.appendingPathComponent(".\(UUID().uuidString).mp4")
        let browserTemporary = temporary.deletingPathExtension().appendingPathExtension("webm")
        let name = input.deletingPathExtension().lastPathComponent + "-720p30"
        let task = Process()
        let errors = Pipe()
        task.executableURL = URL(fileURLWithPath: ffmpeg)
        var arguments = VideoProfile.preset.arguments(input: input, output: temporary)
        let options = VideoProfile.preset.outputArguments
        if let filter = options.firstIndex(of: "-vf"), options.indices.contains(filter + 1) {
            arguments += ["-map", "0:V:0", "-vf", options[filter + 1], "-an", "-c:v", "libvpx-vp9",
                          "-deadline", "realtime", "-cpu-used", "6", "-crf", "30", "-b:v", "0", browserTemporary.path]
        }
        task.arguments = arguments
        task.standardOutput = FileHandle.nullDevice
        task.standardError = errors
        process = task

        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try task.run()
        } catch {
            process = nil
            status = "Dönüştürme başlatılamadı. \(error.localizedDescription)"
            return
        }

        isWorking = true
        status = "Dönüştürülüyor · \(input.lastPathComponent)"
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let details = errors.fileHandleForReading.readDataToEndOfFile()
            task.waitUntilExit()
            let succeeded = task.terminationStatus == 0
            Task { @MainActor in
                self?.finish(temporary: temporary, browserTemporary: browserTemporary, name: name, key: key,
                             succeeded: succeeded, details: details)
            }
        }
    }

    private func finish(temporary: URL, browserTemporary: URL, name: String, key: String, succeeded: Bool, details: Data) {
        let cancelled = status == "İptal ediliyor…"
        defer {
            try? FileManager.default.removeItem(at: temporary)
            try? FileManager.default.removeItem(at: browserTemporary)
            process = nil
            isWorking = false
        }
        if cancelled {
            status = "Dönüştürme iptal edildi."
            return
        }
        guard succeeded else {
            let message = String(decoding: details.suffix(900), as: UTF8.self)
            status = "Video dönüştürülemedi. \(message)"
            return
        }

        let manager = FileManager.default
        var index = 1
        while true {
            let suffix = index == 1 ? "" : "-\(index)"
            let destination = VideoProfile.outputFolder.appendingPathComponent(name + suffix + ".mp4")
            let browserDestination = destination.deletingPathExtension().appendingPathExtension("webm")
            if manager.fileExists(atPath: browserDestination.path) { index += 1; continue }
            do {
                try manager.moveItem(at: temporary, to: destination)
                do { try manager.moveItem(at: browserTemporary, to: browserDestination) }
                catch {
                    try? manager.removeItem(at: destination)
                    status = "Kamera kopyası kaydedilemedi. \(error.localizedDescription)"
                    return
                }
                let previous = video(for: key)
                assignments[key] = destination.lastPathComponent
                UserDefaults.standard.set(assignments, forKey: "virtualCamera.assignments")
                if automatic { syncAccount() }
                else if active == previous, previous != nil { play(destination) }
                status = "Karşılama videosu kaydedildi."
                return
            } catch let error as NSError where error.domain == NSCocoaErrorDomain
                        && error.code == NSFileWriteFileExistsError {
                index += 1
            } catch {
                status = "Çıktı kaydedilemedi. \(error.localizedDescription)"
                return
            }
        }
    }

    func cancel() {
        guard let process, process.isRunning else { return }
        status = "İptal ediliyor…"
        process.terminate()
    }
}

struct VirtualCameraPage: View {
    @ObservedObject var converter: VirtualCameraConverter
    @ObservedObject var payda: PaydaBridge
    @ObservedObject var permissions: GozcuPermissions
    @State private var player = AVPlayer()
    @State private var showSetupDetails = false
    @State private var openedConnectionSettings = false
    private let profile = VideoProfile.preset

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                PageHeader(section: .virtualCamera)
                Text(profile.summary).font(.callout).foregroundStyle(.secondary).help(profile.details)
                if converter.connected {
                    Label("Kamera hazır", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                } else {
                    setup
                }
                if converter.connected { controls }
                if !converter.status.isEmpty { Text(converter.status).textSelection(.enabled) }
                if converter.isWorking {
                    HStack {
                        ProgressView().controlSize(.small)
                        Button("İptal", action: converter.cancel)
                    }
                }
            }
            .padding(Theme.pagePadding)
        }
        .onChange(of: converter.active, initial: true) { _, url in
            player.replaceCurrentItem(with: url.map { AVPlayerItem(url: $0) })
            player.isMuted = true
            player.play()
        }
        .onDisappear { player.pause() }
    }

    private var setup: some View {
        VStack(alignment: .leading, spacing: 10) {
            if converter.installing {
                ProgressView("Sanal kamera hazırlanıyor…")
            } else if !converter.setupStarted || !converter.installed {
                Button("Kur", action: converter.install).buttonStyle(.borderedProminent)
                if !converter.status.isEmpty {
                    DisclosureGroup("Kurulum yardımı", isExpanded: $showSetupDetails) {
                        Link("Resmî SplitCam indirme sayfası", destination: profile.download)
                    }
                }
            } else if converter.reconnecting {
                ProgressView("Kamera bağlantısı kontrol ediliyor…")
            } else {
                Text("Kamerayı bir kez bağla").font(.headline)
                Text(openedConnectionSettings
                     ? "Adres kopyalandı. Kamera ayarlarında Browser kaynağına yapıştır. Bağlantı kurulunca pencere kendiliğinden gizlenir."
                     : "Kamera ayarlarını açtığında Gözcü kaynak adresini otomatik kopyalar.")
                Button("Kamera Ayarlarını Aç") {
                    openedConnectionSettings = true
                    showSetupDetails = true
                    converter.openConnectionSettings()
                }.buttonStyle(.borderedProminent)
                if converter.cameraPermissionDenied {
                    Text("Gözcü’nün sanal kameradan test karesi alabilmesi için Kamera iznini aç.")
                    Link("Kamera İznini Aç", destination: URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Camera")!)
                }
                if converter.detectedFormat == nil {
                    DisclosureGroup("Kamera uzantısı görünmüyor") {
                        if #available(macOS 15, *) {
                            Text("Sistem Ayarları → Genel → Giriş Öğeleri ve Uzantılar → Kamera Uzantıları. SplitCam’i aç ve Gözcü’ye dön.")
                            Link("Uzantı Ayarlarını Aç", destination: URL(string: "x-apple.systempreferences:com.apple.ExtensionsPreferences")!)
                        } else {
                            Text("Sistem Ayarları → Gizlilik ve Güvenlik. SplitCam sistem yazılımı için İzin Ver’i seç ve Gözcü’ye dön.")
                            Link("Gizlilik ve Güvenliği Aç", destination: URL(string: "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension")!)
                        }
                    }
                }
                DisclosureGroup("Bağlantı adımları", isExpanded: $showSetupDetails) {
                    VStack(alignment: .leading, spacing: 8) {
                        if let format = converter.detectedFormat {
                            Text("Algılanan çıkış · \(format)").foregroundStyle(.secondary)
                        }
                        ForEach(profile.steps.indices, id: \.self) { index in
                            let step = profile.steps[index]
                            Text("\(index + 1). \(step.title)").font(.subheadline.bold())
                            Text(step.mac)
                        }
                        Text(converter.feedURL.absoluteString)
                            .font(.system(.caption, design: .monospaced)).textSelection(.enabled)
                    }.padding(.top, 6)
                }
            }
        }
    }

    private var controls: some View {
        VStack(alignment: .leading, spacing: 12) {
            Toggle("Payda hesabına göre otomatik oynat", isOn: $converter.automatic)
                .disabled(!permissions.accessibilityGranted)
            if !permissions.accessibilityGranted {
                Text("Payda hesabını otomatik algılamak için Gözcü’ye Erişilebilirlik izni ver.")
                    .font(.callout).foregroundStyle(.secondary)
                Button("Erişilebilirlik İzni Ver") { permissions.request(.accessibility) }
            }
            if converter.active != nil {
                VideoPlayer(player: player).frame(width: 144, height: 256)
                Button("Durdur") { converter.play(nil, manual: true) }
            }
            if let config = payda.config {
                ForEach(config.accounts, id: \.self) { account in
                    let key = converter.key(project: config.id, account: account)
                    HStack {
                        VStack(alignment: .leading) {
                            Text(account).font(.headline)
                            Text(converter.video(for: key)?.lastPathComponent ?? "Karşılama videosunu buraya bırak")
                                .foregroundStyle(.secondary).lineLimit(1)
                        }
                        Spacer()
                        Button("Video Seç…") { converter.chooseVideo(for: key) }.disabled(converter.isWorking)
                        if let video = converter.video(for: key) {
                            Button("Oynat") { converter.play(video, manual: true) }
                                .disabled(!converter.connected)
                        }
                    }
                    .card(padding: 12)
                    .dropDestination(for: URL.self) { urls, _ in
                        guard urls.count == 1, let url = urls.first, !converter.isWorking else { return false }
                        converter.convert(url, for: key)
                        return true
                    }
                }
            } else {
                Text("Karşılama videosu atamak için Payda’da bir proje seç.")
            }
        }
    }
}
