import AppKit
import SwiftUI
import UniformTypeIdentifiers

@MainActor
struct AccessView: View {
    @ObservedObject var controller: AccessController
    @State private var removing: AccessTarget?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageHeader(section: .access) { overallPill }
                if controller.helperOutdated || controller.pendingSetup { updateBanner }
                appsCard
                engineCard
                if !controller.message.isEmpty {
                    Text(controller.message).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                }
                Text("IP adresini ya da ülkeni değiştirmez; engellenen bağlantıları yerel bir DPI aşma motoru ve şifreli DNS (Cloudflare DoH) ile açar. Mac’in genel ağ ayarlarına dokunmaz. Chromium/Electron uygulamalarında (Chrome, Discord, Brave…) ve vekil ortam değişkenini okuyan uygulamalarda (Roblox gibi) çalışır; Safari gibi sistem ağ ayarını kullananlarda çalışmayabilir. Satırdaki “bağlı” göstergesi gerçek bağlantıyı ölçer.")
                    .font(.caption).foregroundStyle(.tertiary)
            }
            .padding(Theme.pagePadding)
            .frame(maxWidth: 860, alignment: .leading)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .onAppear { controller.startMonitoring() }
        .onDisappear { controller.stopMonitoring() }
        .confirmationDialog("Listeden çıkarılsın mı?", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }),
                            presenting: removing) { target in
            Button("Çıkar", role: .destructive) { controller.remove(target) }
            Button("Vazgeç", role: .cancel) {}
        } message: { target in
            Text("\(target.name) bundan sonra korumasız açılır. Şu an açıksa kapatılmaz.")
        }
    }

    // MARK: - Durum

    @ViewBuilder private var overallPill: some View {
        if let status = controller.status {
            if !status.installed { StatusPill(text: "Kurulmadı", kind: .warning) }
            else if !status.enabled { StatusPill(text: "Koruma kapalı", kind: .off) }
            else if status.serviceRunning { StatusPill(text: "Koruma açık", kind: .ok) }
            else { StatusPill(text: "Bekçi çalışmıyor", kind: .warning) }
        } else {
            StatusPill(text: controller.helperAvailable ? "Denetleniyor" : "Yardımcı yok", kind: .off)
        }
    }

    private var updateBanner: some View {
        HStack(spacing: 12) {
            Image(systemName: "arrow.triangle.2.circlepath").font(.title3).foregroundStyle(HubSection.access.tint)
            VStack(alignment: .leading, spacing: 2) {
                Text("Çoklu uygulama desteği için yardımcı güncelleniyor").font(.callout.weight(.semibold))
                Text(NSWorkspace.shared.runningApplications.contains { $0.bundleIdentifier == "com.roblox.RobloxPlayer" }
                     ? "Roblox açık olduğu için güncelleme oyun kapanınca kendiliğinden uygulanacak; açık oyunun bağlantısı korunuyor."
                     : "Seçtiğin uygulamalar güncelleme bitince korunmaya başlar.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            Button("Şimdi dene") { controller.install() }.disabled(controller.busy)
        }
        .card(padding: 14)
    }

    // MARK: - Uygulamalar

    private var appsCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("Korunan uygulamalar").font(.headline)
                Spacer()
                Button { chooseApplication() } label: { Label("Uygulama ekle…", systemImage: "plus") }
                    .buttonStyle(.borderedProminent).tint(HubSection.access.tint)
                    .disabled(controller.busy || !controller.helperAvailable)
            }
            if controller.targets.isEmpty {
                Text("Henüz uygulama seçilmedi. “Uygulama ekle…” ile başla.").foregroundStyle(.secondary).font(.callout)
                    .padding(.vertical, 8)
            } else {
                VStack(spacing: 0) {
                    ForEach(Array(controller.targets.enumerated()), id: \.element.id) { index, target in
                        if index > 0 { Divider().padding(.leading, 52) }
                        row(target)
                    }
                }
            }
            Toggle("Seçilen uygulamalar açılırken otomatik koru", isOn: Binding(
                get: { controller.status?.enabled ?? false }, set: { controller.setEnabled($0) }))
                .toggleStyle(.switch)
                .disabled(controller.busy || controller.status?.installed != true)
        }
        .card()
    }

    private func row(_ target: AccessTarget) -> some View {
        let live = controller.liveStatus(for: target)
        return HStack(spacing: 12) {
            Image(nsImage: NSWorkspace.shared.icon(forFile: target.bundlePath))
                .resizable().frame(width: 36, height: 36)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(target.name).font(.callout.weight(.semibold))
                    Text(target.kindTitle).font(.caption2.weight(.medium))
                        .padding(.horizontal, 6).padding(.vertical, 1)
                        .background(Theme.subtleFill, in: Capsule())
                        .foregroundStyle(.secondary)
                }
                Text(target.bundlePath.replacingOccurrences(of: NSHomeDirectory(), with: "~"))
                    .font(.caption).foregroundStyle(.tertiary).lineLimit(1).truncationMode(.middle)
            }
            Spacer(minLength: 8)
            statePill(live)
            actions(target, live)
            Button { removing = target } label: { Image(systemName: "minus.circle").foregroundStyle(.secondary) }
                .buttonStyle(.plain).help("Listeden çıkar").accessibilityLabel("\(target.name) listeden çıkar")
                .disabled(controller.busy)
        }
        .padding(.vertical, 9)
    }

    @ViewBuilder private func statePill(_ live: AccessTargetStatus?) -> some View {
        if controller.helperOutdated {
            StatusPill(text: "Güncellemeden sonra", kind: .off)
        } else if let live {
            if !live.installed { StatusPill(text: "Bulunamadı", kind: .warning) }
            else if !live.running { StatusPill(text: "Kapalı", kind: .off) }
            else if live.needsRestart { StatusPill(text: "Yeniden başlatılmalı", kind: .warning) }
            else if live.proxied && live.connected { StatusPill(text: "Korumalı · bağlı", kind: .ok) }
            else if live.proxied { StatusPill(text: "Korumalı · bağlantı bekleniyor", kind: .info) }
            else { StatusPill(text: "Korumasız", kind: .warning) }
        } else {
            StatusPill(text: "—", kind: .off)
        }
    }

    @ViewBuilder private func actions(_ target: AccessTarget, _ live: AccessTargetStatus?) -> some View {
        if target.kind == "roblox", controller.status?.installed == true {
            Button("Roblox’u güncelle") { controller.updateRoblox() }
                .disabled(controller.busy || !controller.helperAvailable || live?.running == true)
                .help("Roblox kapalıyken resmî güncellemeyi Engelsiz Erişim üzerinden indirip kurar.")
        }
        if !controller.helperOutdated, let live, live.installed {
            if live.running && (live.needsRestart || !live.proxied) {
                Button("Yeniden başlat") { controller.relaunch(target) }.disabled(controller.busy)
                    .help("Uygulamayı kibarca kapatıp korumalı açar; kaydedilmemiş belge varsa kapatmaz.")
            } else if !live.running {
                Button("Korumalı aç") { controller.launch(target) }.disabled(controller.busy)
            }
        }
    }

    private func chooseApplication() {
        let panel = NSOpenPanel()
        panel.title = "Korunacak uygulamayı seç"
        panel.prompt = "Ekle"
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.allowedContentTypes = [.applicationBundle]
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        guard panel.runModal() == .OK else { return }
        for url in panel.urls { controller.add(applicationAt: url) }
    }

    // MARK: - Motor

    private var engineCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Bağlantı motoru").font(.headline)
            if let status = controller.status {
                HStack(spacing: 22) {
                    stateRow("Bekçi", status.serviceRunning)
                    stateRow("DPI motoru kurulu", status.engineInstalled)
                    stateRow("Motor çalışıyor", status.proxyRunning)
                }
                Text("Motor yalnız korunan bir uygulama açıkken çalışır; hepsi kapanınca kendiliğinden durur.")
                    .font(.caption).foregroundStyle(.secondary)
                if let error = status.lastError, !error.isEmpty {
                    Label(error, systemImage: "exclamationmark.triangle.fill").font(.callout).foregroundStyle(.orange)
                }
            }
            HStack {
                Button("Bağlantıyı sına") { controller.checkReachability() }
                    .disabled(controller.busy || controller.status?.proxyRunning != true)
                    .help("Motor çalışırken roblox.com ve discord.com’a korumalı yoldan ulaşılabildiğini ölçer")
                ForEach(controller.reachability.sorted(by: { $0.key < $1.key }), id: \.key) { host, ok in
                    Label(host, systemImage: ok ? "checkmark.circle.fill" : "xmark.circle.fill")
                        .foregroundStyle(ok ? .green : .red).font(.caption)
                }
                Spacer()
                if controller.busy { ProgressView().controlSize(.small) }
                Button(controller.status?.installed == true ? "Yardımcıyı yeniden kur" : "Kur ve otomatikleştir") { controller.install() }
                    .disabled(controller.busy || !controller.helperAvailable)
            }
        }
        .card()
    }

    private func stateRow(_ title: String, _ on: Bool) -> some View {
        Label(title, systemImage: on ? "checkmark.circle.fill" : "circle")
            .foregroundStyle(on ? Color.primary : Color.secondary)
            .font(.callout)
    }
}
