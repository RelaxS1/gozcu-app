import AppKit
import SwiftUI
import UniformTypeIdentifiers

enum SplitCamVideoProfile {
    static let title = "720 × 1280 · Sabit 30 FPS · H.264 MP4"
    static let outputFolder = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Movies/SplitCam", isDirectory: true)
    static var ffmpeg: String? {
        ["/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg"]
            .first { FileManager.default.isExecutableFile(atPath: $0) }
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
    private var process: Process?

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
              contentType.conforms(to: .movie) else {
            status = "Bir video dosyası seç."
            return
        }
        guard let ffmpeg = SplitCamVideoProfile.ffmpeg else {
            status = "FFmpeg bulunamadı. Kurulum sekmesindeki FFmpeg adımını tamamla."
            return
        }

        output = nil
        let folder = SplitCamVideoProfile.outputFolder
        let temporary = folder.appendingPathComponent(".\(UUID().uuidString).mp4")
        let name = input.deletingPathExtension().lastPathComponent + "-720p30"
        let task = Process()
        let errors = Pipe()
        task.executableURL = URL(fileURLWithPath: ffmpeg)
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
            let details = errors.fileHandleForReading.readDataToEndOfFile()
            task.waitUntilExit()
            let succeeded = task.terminationStatus == 0
            Task { @MainActor in
                self?.finish(temporary: temporary, name: name, succeeded: succeeded, details: details)
            }
        }
    }

    private func finish(temporary: URL, name: String, succeeded: Bool, details: Data) {
        let cancelled = status == "İptal ediliyor…"
        defer {
            try? FileManager.default.removeItem(at: temporary)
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
            let destination = SplitCamVideoProfile.outputFolder.appendingPathComponent(name + suffix + ".mp4")
            do {
                try manager.moveItem(at: temporary, to: destination)
                output = destination
                status = "Video hazır."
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

struct SplitCamPage: View {
    @StateObject private var converter = SplitCamConverter()
    @State private var isTargeted = false
    @State private var tab = 0
    @State private var step = 0
    @State private var launchError = ""
    @State private var installed = false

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
            TabView(selection: $tab) {
                convertTab.tabItem { Label("Dönüştür", systemImage: "film") }.tag(0)
                setupTab.tabItem { Label(installed ? "Kullanım" : "Kurulum", systemImage: "list.bullet.rectangle") }.tag(1)
            }
        }
        .padding(Theme.pagePadding)
        .onAppear {
            installed = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.splitcamera.SplitCam") != nil
            if !installed { tab = 1 }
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
            if let output = converter.output {
                Text(output.lastPathComponent).foregroundStyle(.secondary).textSelection(.enabled)
                HStack {
                    Button("Finder’da Göster") {
                        NSWorkspace.shared.activateFileViewerSelecting([output])
                    }
                    Button("SplitCam’i Aç", action: openSplitCam)
                }
                Text("Dosyayı SplitCam’de bir video kaynağı olarak ekle.")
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
                if SplitCamVideoProfile.ffmpeg == nil {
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
