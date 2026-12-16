import AppKit
import AVFoundation
import AVKit
import SwiftUI
import UniformTypeIdentifiers

enum SplitCamVideoProfile {
    static let title = "720 × 1280 · Sabit 30 FPS · H.264 MP4"
    static let outputFolder = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Movies/SplitCam", isDirectory: true)
    struct Tools {
        let ffmpeg: URL
        let ffprobe: URL
    }

    static var tools: Tools? {
        for path in ["/opt/homebrew/bin", "/usr/local/bin"] {
            let bin = URL(fileURLWithPath: path, isDirectory: true)
            let ffmpeg = bin.appendingPathComponent("ffmpeg")
            let ffprobe = bin.appendingPathComponent("ffprobe")
            if [ffmpeg, ffprobe].allSatisfy({ FileManager.default.isExecutableFile(atPath: $0.path) }) {
                return Tools(ffmpeg: ffmpeg, ffprobe: ffprobe)
            }
        }
        return nil
    }

    struct Stream: Decodable {
        let codec_type: String
        let codec_name, pix_fmt, avg_frame_rate, sample_rate: String?
        let width, height, channels: Int?
    }

    private struct Inspection: Decodable {
        let streams: [Stream]
    }

    static func inspect(_ output: URL, using ffprobe: URL) throws -> Bool {
        let task = Process()
        let result = Pipe()
        task.executableURL = ffprobe
        task.arguments = ["-v", "error", "-show_entries",
            "stream=codec_type,codec_name,width,height,pix_fmt,avg_frame_rate,sample_rate,channels",
            "-of", "json", output.path]
        task.standardOutput = result
        task.standardError = FileHandle.nullDevice
        try task.run()
        let data = result.fileHandleForReading.readDataToEndOfFile()
        task.waitUntilExit()
        guard task.terminationStatus == 0 else { return false }
        let streams = try JSONDecoder().decode(Inspection.self, from: data).streams
        let video = streams.filter { $0.codec_type == "video" }
        let audio = streams.filter { $0.codec_type == "audio" }
        guard video.count == 1, let stream = video.first else { return false }
        return stream.codec_name == "h264" && stream.width == 720 && stream.height == 1280
            && stream.pix_fmt == "yuv420p" && stream.avg_frame_rate == "30/1"
            && audio.count <= 1 && audio.allSatisfy {
                $0.codec_name == "aac" && $0.sample_rate == "48000" && $0.channels == 2
            }
    }

    static func arguments(input: URL, temporaryOutput: URL) -> [String] {
        [
            "-nostdin", "-hide_banner", "-loglevel", "error",
            "-i", input.path, "-map", "0:V:0", "-map", "0:a:0?",
            "-vf", "fps=30,scale=720:1280:flags=lanczos:force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1,pad=720:1280:(ow-iw)/2:(oh-ih)/2,format=yuv420p",
            "-fps_mode", "cfr", "-c:v", "libx264", "-profile:v", "high",
            "-preset", "medium", "-crf", "17", "-color_range", "tv",
            "-colorspace", "bt709", "-color_trc", "bt709", "-color_primaries", "bt709",
            "-c:a", "aac", "-ar", "48000", "-ac", "2", "-b:a", "144k",
            "-movflags", "+faststart", temporaryOutput.path
        ]
    }
}

@MainActor
final class SplitCamConverter: ObservableObject {
    @Published var status = ""
    @Published var output: URL?
    @Published var isWorking = false
    @Published private(set) var cameras: [String] = []
    private var process: Process?
    private var cancelled = false

    init() {
        if let path = UserDefaults.standard.string(forKey: "SplitCam.LastOutput"),
           FileManager.default.isReadableFile(atPath: path) {
            output = URL(fileURLWithPath: path)
        }
    }

    nonisolated static func cameraDevices() -> [AVCaptureDevice] {
        AVCaptureDevice.DiscoverySession(deviceTypes: [.external], mediaType: .video, position: .unspecified)
            .devices.filter {
                $0.modelID.localizedCaseInsensitiveContains("SplitCam")
                    || $0.localizedName.localizedCaseInsensitiveContains("SplitCam")
            }
    }

    func checkCameras() {
        cameras = Self.cameraDevices().map(\.localizedName).sorted()
    }

    func chooseVideo() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.movie, .video, .mpeg4Movie]
        panel.message = "SplitCam için dönüştürülecek videoyu seç."
        panel.begin { [weak self] result in
            if result == .OK, let url = panel.url { self?.convert(url) }
        }
    }

    func convert(_ input: URL) {
        guard !isWorking, input.isFileURL else { return }
        guard let contentType = try? input.resourceValues(forKeys: [.contentTypeKey]).contentType,
              contentType.conforms(to: .movie) || contentType.conforms(to: .video) else {
            status = "Bir video dosyası seç."
            return
        }
        guard let tools = SplitCamVideoProfile.tools else {
            status = "FFmpeg veya ffprobe bulunamadı. Kurulum sekmesindeki FFmpeg adımını tamamla."
            return
        }

        cancelled = false
        let folder = SplitCamVideoProfile.outputFolder
        let temporary = folder.appendingPathComponent(".\(UUID().uuidString).mp4")
        let name = input.deletingPathExtension().lastPathComponent + "-720p30"
        let task = Process()
        let errors = Pipe()
        task.executableURL = tools.ffmpeg
        task.arguments = SplitCamVideoProfile.arguments(input: input, temporaryOutput: temporary)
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
            var details = Data()
            while let chunk = try? errors.fileHandleForReading.read(upToCount: 8192), !chunk.isEmpty {
                details.append(chunk)
                if details.count > 4096 { details = Data(details.suffix(4096)) }
            }
            task.waitUntilExit()
            let encoded = task.terminationStatus == 0
            let verified = encoded && (try? SplitCamVideoProfile.inspect(temporary, using: tools.ffprobe)) == true
            let diagnostic = String(decoding: details.suffix(900), as: UTF8.self)
            Task { @MainActor in
                guard let self else {
                    try? FileManager.default.removeItem(at: temporary)
                    return
                }
                self.finish(temporary: temporary, name: name, encoded: encoded, verified: verified, diagnostic: diagnostic)
            }
        }
    }

    private func finish(temporary: URL, name: String, encoded: Bool, verified: Bool, diagnostic: String) {
        defer {
            try? FileManager.default.removeItem(at: temporary)
            process = nil
            isWorking = false
        }
        if cancelled {
            status = "Dönüştürme iptal edildi."
            return
        }
        guard verified else {
            status = encoded ? "Çıktı video profiline uymadı."
                : "Video dönüştürülemedi. \(diagnostic)"
            return
        }

        let manager = FileManager.default
        var index = 1
        while true {
            let suffix = index == 1 ? "" : "-\(index)"
            let destination = SplitCamVideoProfile.outputFolder.appendingPathComponent(name + suffix + ".mp4")
            do {
                try manager.moveItem(at: temporary, to: destination)
                output = destination
                UserDefaults.standard.set(destination.path, forKey: "SplitCam.LastOutput")
                status = "Video hazır. Çıktı profili doğrulandı."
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
        guard isWorking, !cancelled else { return }
        cancelled = true
        status = "İptal ediliyor…"
        if let process, process.isRunning { process.terminate() }
    }
}

struct SplitCamPage: View {
    @ObservedObject var converter: SplitCamConverter
    @State private var isTargeted = false
    @State private var tab = 0
    @State private var step = 0
    @State private var launchError = ""
    @State private var installed = false
    @State private var preview: AVPlayer?
    @State private var cameraPreview: String?
    @Environment(\.controlActiveState) private var controlActiveState

    private let setup = [
        ("SplitCam’i yükle",
         "Resmî indirme sayfasında macOS sürümünü seç. İndirilen paketi aç ve SplitCam’i Applications klasörüne taşı."),
        ("Sanal kamerayı etkinleştir",
         "SplitCam’i aç. macOS sistem uzantısı onayı isterse ekrandaki adımları izle. Ardından SplitCam ana penceresinin altındaki kamera simgesinden sanal kamerayı aç."),
        ("Dikey sahneyi ayarla",
         "Sağ üstten dikey görünümü seç. Portre çıkışı için 720 × 1280 ve 30 FPS’yi kullan. Ana pencerenin sağ altındaki RESOLUTION ve FPS göstergelerini kontrol et."),
        ("Videoyu ekle",
         "Dönüştür sekmesinde videonu hazırla. Çıktıyı SplitCam’de Media Layers bölümündeki + düğmesinden video dosyası olarak ekle. Sürekli oynatmak için önizlemedeki döngü simgesini kullan."),
        ("Kamerayı seç ve test et",
         "Telegram veya WhatsApp’ın kamera seçiminde SplitCam kamera aygıtını seç. Görüntüyü önizle ve ses gerekiyorsa uygulamanın mikrofonunu ayrıca seç.")
    ]

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            PageHeader(section: .splitCam)
            Text(SplitCamVideoProfile.title).font(.callout.monospacedDigit()).foregroundStyle(.secondary)
            HStack {
                Label(converter.cameras.isEmpty ? "SplitCam kamerası algılanmadı" : converter.cameras.joined(separator: " · "),
                      systemImage: converter.cameras.isEmpty ? "video.slash" : "video")
                    .foregroundStyle(.secondary).font(.callout)
                Spacer()
                if !converter.cameras.isEmpty {
                    Menu("Kamerayı Önizle") {
                        ForEach(converter.cameras, id: \.self) { camera in
                            Button(camera) { cameraPreview = camera }
                        }
                    }
                }
                Button("Yenile") { checkSetup() }
            }
            TabView(selection: $tab) {
                convertTab.tabItem { Label("Dönüştür", systemImage: "film") }.tag(0)
                setupTab.tabItem { Label(installed ? "Kullanım" : "Kurulum", systemImage: "list.bullet.rectangle") }.tag(1)
            }
        }
        .padding(Theme.pagePadding)
        .onAppear {
            checkSetup()
            if !installed { tab = 1 }
        }
        .onChange(of: controlActiveState) { _, state in
            if state == .key { checkSetup() }
        }
        .sheet(isPresented: Binding(get: { cameraPreview != nil }, set: { if !$0 { cameraPreview = nil } })) {
            if let cameraPreview {
                SplitCamLivePreview(name: cameraPreview)
                    .frame(width: 430, height: 550)
            }
        }
        .sheet(isPresented: Binding(get: { preview != nil }, set: { if !$0 { preview?.pause(); preview = nil } })) {
            if let preview {
                VStack {
                    VideoPlayer(player: preview).frame(minWidth: 320, minHeight: 460)
                    Button("Kapat") { preview.pause(); self.preview = nil }
                }.padding()
            }
        }
    }

    private var convertTab: some View {
        VStack(alignment: .leading, spacing: 14) {
            VStack(spacing: 12) {
                Image(systemName: "film").font(.system(size: 34)).foregroundStyle(.tint)
                Text("Videonu buraya bırak").font(.title2.weight(.medium))
                Button("Video Seç…", action: converter.chooseVideo)
                    .buttonStyle(.borderedProminent)
                    .disabled(converter.isWorking)
            }
            .frame(maxWidth: .infinity, minHeight: 175)
            .background(isTargeted ? Color.accentColor.opacity(0.16) : Color.secondary.opacity(0.07),
                        in: RoundedRectangle(cornerRadius: 14))
            .overlay(RoundedRectangle(cornerRadius: 14)
                .strokeBorder(Color.secondary.opacity(0.5), style: StrokeStyle(lineWidth: 1, dash: [5, 5])))
            .dropDestination(for: URL.self) { urls, _ in
                guard urls.count == 1, let url = urls.first, url.isFileURL, !converter.isWorking else { return false }
                converter.convert(url)
                return true
            } isTargeted: { isTargeted = $0 }

            if !converter.status.isEmpty {
                Text(converter.status).lineLimit(4).textSelection(.enabled)
            }
            if converter.isWorking {
                HStack {
                    ProgressView().controlSize(.small)
                    Button("İptal", action: converter.cancel)
                }
            }
            if let output = converter.output, FileManager.default.isReadableFile(atPath: output.path) {
                Label(output.lastPathComponent, systemImage: "film").foregroundStyle(.secondary).draggable(output)
                HStack {
                    Button("Finder’da Göster") {
                        NSWorkspace.shared.activateFileViewerSelecting([output])
                    }
                    Button("Önizle") { preview = AVPlayer(url: output) }
                    Button("Dosyayı SplitCam’de Aç") { sendToSplitCam(output) }
                }
                Text("SplitCam’de sahneye eklemek için dosyayı kaynaklar alanına sürükle veya medya dosyası olarak seç.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            if !launchError.isEmpty { Text(launchError).foregroundStyle(.secondary) }
            Spacer(minLength: 0)
        }
        .padding(16)
    }

    private var setupTab: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Adım \(step + 1) / \(setup.count)").foregroundStyle(.secondary)
            Text(setup[step].0).font(.title2.weight(.semibold))
            Text(setup[step].1).fixedSize(horizontal: false, vertical: true)
            if step == 0 {
                Link("Resmî SplitCam indirme sayfası", destination: URL(string: "https://splitcam.com/download")!)
                if SplitCamVideoProfile.tools == nil {
                    Text("Dönüştürücü için Homebrew ile FFmpeg yükle.")
                    Text("brew install ffmpeg").font(.system(.body, design: .monospaced)).textSelection(.enabled)
                }
            }
            if step == 1 || step == 2 { Button("SplitCam’i Aç", action: openSplitCam) }
            if !launchError.isEmpty { Text(launchError).foregroundStyle(.secondary) }
            Spacer()
            HStack {
                Button("Geri") { step -= 1 }.disabled(step == 0)
                Spacer()
                Button(step == setup.count - 1 ? "Dönüştürmeye geç" : "İleri") {
                    if step == setup.count - 1 { tab = 0 } else { step += 1 }
                }.buttonStyle(.borderedProminent)
            }
        }.padding(16)
    }

    private func checkSetup() {
        installed = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.splitcamera.SplitCam") != nil
        converter.checkCameras()
    }

    private func sendToSplitCam(_ output: URL) {
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.splitcamera.SplitCam") else {
            openSplitCam()
            return
        }
        launchError = ""
        NSWorkspace.shared.open([output], withApplicationAt: url, configuration: .init()) { _, error in
            DispatchQueue.main.async {
                if let error { launchError = error.localizedDescription }
                checkSetup()
            }
        }
    }

    private func openSplitCam() {
        guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.splitcamera.SplitCam") else {
            launchError = "SplitCam bulunamadı. Kurulum sekmesinden indirebilirsin."
            return
        }
        launchError = ""
        NSWorkspace.shared.openApplication(at: url, configuration: .init()) { _, error in
            if let error {
                DispatchQueue.main.async { launchError = error.localizedDescription }
            }
        }
    }
}

private struct SplitCamLivePreview: View {
    let name: String
    @Environment(\.dismiss) private var dismiss
    @State private var message = "Kameraya bağlanılıyor…"

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(name).font(.headline)
            SplitCamCaptureView(name: name, message: $message)
                .background(.black)
            Text(message).font(.callout).foregroundStyle(.secondary)
            Button("Kapat") { dismiss() }.keyboardShortcut(.cancelAction)
        }
        .padding()
    }
}

private struct SplitCamCaptureView: NSViewRepresentable {
    let name: String
    @Binding var message: String

    func makeCoordinator() -> Coordinator { Coordinator(name: name, message: $message) }

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        let preview = AVCaptureVideoPreviewLayer(session: context.coordinator.session)
        preview.videoGravity = .resizeAspect
        view.wantsLayer = true
        view.layer = preview
        context.coordinator.start()
        return view
    }

    func updateNSView(_ view: NSView, context: Context) {}

    static func dismantleNSView(_ view: NSView, coordinator: Coordinator) {
        coordinator.stop()
    }

    final class Coordinator: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate, @unchecked Sendable {
        let session = AVCaptureSession()
        private let queue = DispatchQueue(label: "Gozcu.SplitCamPreview")
        private let name: String
        private let message: Binding<String>
        private var active = false
        private var receivedFrame = false
        private var measuredRate = false
        private var firstFrameTime: CMTime?
        private var frameCount = 0

        init(name: String, message: Binding<String>) {
            self.name = name
            self.message = message
        }

        func start() {
            queue.async { self.active = true }
            AVCaptureDevice.requestAccess(for: .video) { [weak self] allowed in
                guard let self else { return }
                self.queue.async {
                    guard self.active else { return }
                    guard allowed else {
                        self.report("Gözcü için Sistem Ayarları’nda Kamera iznini aç.")
                        return
                    }
                    self.configure()
                }
            }
        }

        private func configure() {
            guard let camera = SplitCamConverter.cameraDevices().first(where: { $0.localizedName == name }),
                  let input = try? AVCaptureDeviceInput(device: camera), session.canAddInput(input) else {
                report("SplitCam kamerası açılamadı. SplitCam sanal kamera çıkışını kontrol et.")
                return
            }
            session.addInput(input)
            let output = AVCaptureVideoDataOutput()
            guard session.canAddOutput(output) else {
                report("SplitCam görüntü akışı açılamadı.")
                return
            }
            output.alwaysDiscardsLateVideoFrames = true
            output.setSampleBufferDelegate(self, queue: queue)
            session.addOutput(output)
            session.startRunning()
            if !receivedFrame { report("SplitCam’den ilk kare bekleniyor…") }
            queue.asyncAfter(deadline: .now() + 6) {
                if self.active && !self.receivedFrame {
                    self.report("Görüntü karesi gelmedi. SplitCam’de çıktı açık mı kontrol et.")
                }
            }
        }

        func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
            guard active, !measuredRate, let image = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
            let size = "\(CVPixelBufferGetWidth(image)) × \(CVPixelBufferGetHeight(image))"
            let timestamp = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
            if !receivedFrame {
                receivedFrame = true
                firstFrameTime = timestamp
                report("Canlı kare alındı · \(size)")
            }
            frameCount += 1
            guard let firstFrameTime else { return }
            let elapsed = CMTimeSubtract(timestamp, firstFrameTime).seconds
            guard elapsed.isFinite, elapsed >= 2 else { return }
            measuredRate = true
            let fps = Double(frameCount - 1) / elapsed
            report("Canlı çıkış · \(size) · yaklaşık \(fps.formatted(.number.precision(.fractionLength(1)))) FPS")
        }

        func stop() {
            queue.async {
                self.active = false
                if self.session.isRunning { self.session.stopRunning() }
            }
        }

        private func report(_ text: String) {
            DispatchQueue.main.async { self.message.wrappedValue = text }
        }
    }
}
