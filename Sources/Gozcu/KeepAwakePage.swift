import AppKit
import GozcuCore
import SwiftUI
import UniformTypeIdentifiers

/// "Sürekli açık" sayfası: elle anahtar, "bu uygulamalar açıkken uyuma" listesi, fare kıpırdatma.
@MainActor
struct KeepAwakePage: View {
    @ObservedObject private var awake = KeepAwake.shared
    @State private var problem: String?
    @State private var runningApps: [WatchedApp] = []

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageHeader(section: .awake) { KeepAwakeBadge(awake: awake) }
                switchCard
                appsCard
                mouseCard
                notes
            }
            .padding(Theme.pagePadding)
            .frame(maxWidth: .infinity, alignment: .topLeading)
        }
    }

    // MARK: Anahtar

    private var switchCard: some View {
        card(highlight: awake.isActive) {
            Toggle(isOn: Binding(get: { awake.isOn }, set: change)) {
                VStack(alignment: .leading, spacing: 3) {
                    Text("Sürekli açık").font(.system(size: 17, weight: .semibold))
                    Text(statusText)
                        .font(.callout).foregroundStyle(awake.isActive ? Color.green : .secondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .toggleStyle(.switch)
            .tint(.green)
            .controlSize(.large)
            if let problem { Text(problem).font(.callout).foregroundStyle(.red) }
        }
    }

    private var statusText: String {
        if awake.isOn { return "Mac uyumuyor. Ekran kararabilir; arka plandaki işler sürer." }
        if awake.isActive { return "Anahtar kapalı ama Mac uyumuyor: \(awake.reason)." }
        return "Kapalı. Mac boşta kalınca her zamanki gibi uyur."
    }

    // MARK: Uygulamalar

    private var appsCard: some View {
        card(highlight: !awake.runningWatched.isEmpty) {
            VStack(alignment: .leading, spacing: 3) {
                Text("Bu uygulamalar açıkken Mac uyumasın").font(.headline)
                Text("Listedeki uygulamalardan biri çalıştığı sürece anahtar kapalı olsa bile Mac uyumaz.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            if awake.apps.isEmpty {
                Text("Henüz uygulama eklenmedi.").font(.callout).foregroundStyle(.secondary)
                    .padding(.vertical, 4)
            } else {
                VStack(spacing: 0) {
                    ForEach(awake.apps) { app in
                        appRow(app)
                        if app.id != awake.apps.last?.id { Divider() }
                    }
                }
                .background(Theme.cardFill.opacity(0.5), in: RoundedRectangle(cornerRadius: 8))
            }
            HStack(spacing: 10) {
                Menu {
                    let choices = runningApps.filter { app in !awake.apps.contains { $0.bundleID == app.bundleID } }
                    if choices.isEmpty {
                        Text("Eklenecek açık uygulama yok")
                    } else {
                        Section("Şu an açık olanlar") {
                            ForEach(choices) { app in
                                Button(app.name) { awake.addApp(app) }
                            }
                        }
                    }
                    Divider()
                    Button("Başka bir uygulama seç…") { chooseApplications() }
                } label: {
                    Label("Uygulama ekle", systemImage: "plus")
                }
                .menuStyle(.borderedButton)
                .fixedSize()
                Button("Klasörden seç…") { chooseApplications() }
            }
        }
        .onAppear { refreshRunningApps() }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.didLaunchApplicationNotification)) { _ in
            refreshRunningApps()
        }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.didTerminateApplicationNotification)) { _ in
            refreshRunningApps()
        }
    }

    private func appRow(_ app: WatchedApp) -> some View {
        let running = awake.runningWatched.contains { $0.bundleID == app.bundleID }
        return HStack(spacing: 10) {
            Image(nsImage: NSWorkspace.shared.icon(forFile: app.path))
                .resizable().frame(width: 26, height: 26)
            VStack(alignment: .leading, spacing: 1) {
                Text(app.name).font(.body.weight(.medium))
                HStack(spacing: 5) {
                    Circle().fill(running ? Color.green : Color.secondary.opacity(0.5)).frame(width: 7, height: 7)
                    Text(running ? "Açık — Mac uyumuyor" : "Kapalı")
                        .font(.caption).foregroundStyle(running ? Color.green : .secondary)
                }
            }
            Spacer()
            Button(role: .destructive) { awake.removeApp(bundleID: app.bundleID) } label: {
                Image(systemName: "minus.circle.fill").font(.system(size: 17))
                    .foregroundStyle(Color.red.opacity(0.85))
            }
            .buttonStyle(.plain)
            .help("\(app.name) listeden çıkar")
            .accessibilityLabel("\(app.name) listeden çıkar")
        }
        .padding(.horizontal, 10).padding(.vertical, 8)
    }

    // MARK: Fare

    private var mouseCard: some View {
        card(highlight: awake.jiggle && awake.isActive) {
            Toggle(isOn: Binding(get: { awake.jiggle }, set: { awake.setJiggle($0) })) {
                VStack(alignment: .leading, spacing: 3) {
                    Text("Fareyi 10 dakikada bir kıpırdat").font(.headline)
                    Text(mouseText).font(.callout).foregroundStyle(.secondary)
                }
            }
            .toggleStyle(.switch)
            .tint(.green)
        }
    }

    private var mouseText: String {
        var text = "Mac 10 dakika boşta kalınca imleç 1 nokta oynatılıp geri konur; ekran koruyucu ve kilit gelmez. "
            + "Sen bilgisayar başındayken hiçbir şey yapmaz. Yalnız Mac uyumuyorken çalışır."
        if let last = awake.lastJiggle {
            text += " Son kıpırdatma: \(last.formatted(date: .omitted, time: .shortened))."
        }
        return text
    }

    private var notes: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Bilmen gerekenler").font(.headline)
            Text("• Seçimler hatırlanır; Gözcü açılınca kaldığı gibi uygulanır.")
            Text("• Gözcü kapanırsa engel kalkar ve Mac yine uyuyabilir.")
            Text("• Elektrik kesilirse hiçbir program Mac'i açık tutamaz; bunun için kesintisiz güç kaynağı (UPS) gerekir.")
            Text("• Sistem ayarları değişmez. Menü çubuğundaki dürbüne sağ tıklayınca da anahtar var.")
        }
        .font(.callout).foregroundStyle(.secondary)
    }

    // MARK: Yardımcılar

    private func card<Content: View>(highlight: Bool, @ViewBuilder _ content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 14, content: content)
            .padding(18)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(ToolboxStyle.card, in: RoundedRectangle(cornerRadius: CGFloat(ToolboxStyle.layout.radius)))
            .overlay(RoundedRectangle(cornerRadius: CGFloat(ToolboxStyle.layout.radius))
                .strokeBorder(highlight ? Color.green.opacity(0.6) : ToolboxStyle.border))
    }

    private func change(_ on: Bool) {
        problem = awake.set(on) ? nil : "macOS uyku engelini kabul etmedi; Mac her zamanki gibi uyuyabilir."
    }

    private func refreshRunningApps() {
        let own = Bundle.main.bundleIdentifier
        runningApps = NSWorkspace.shared.runningApplications
            .filter { $0.activationPolicy == .regular && $0.bundleIdentifier != own }
            .compactMap(Self.watched)
            .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    private func chooseApplications() {
        let panel = NSOpenPanel()
        panel.title = "Açıkken Mac'in uyumayacağı uygulamayı seç"
        panel.prompt = "Ekle"
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.allowedContentTypes = [.applicationBundle]
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        guard panel.runModal() == .OK else { return }
        for url in panel.urls {
            guard let bundle = Bundle(url: url), let id = bundle.bundleIdentifier else { continue }
            awake.addApp(WatchedApp(bundleID: id, name: Self.displayName(bundle: bundle, url: url), path: url.path))
        }
    }

    private static func watched(_ app: NSRunningApplication) -> WatchedApp? {
        guard let id = app.bundleIdentifier, let url = app.bundleURL else { return nil }
        return WatchedApp(bundleID: id, name: app.localizedName ?? url.deletingPathExtension().lastPathComponent,
                          path: url.path)
    }

    private static func displayName(bundle: Bundle, url: URL) -> String {
        (bundle.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String)
            ?? (bundle.object(forInfoDictionaryKey: "CFBundleName") as? String)
            ?? url.deletingPathExtension().lastPathComponent
    }
}
