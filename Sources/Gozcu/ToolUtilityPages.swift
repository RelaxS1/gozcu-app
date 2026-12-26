import GozcuCore
import SwiftUI

struct SentenceToolPage: View {
    @AppStorage("noktalamaDuzelticiAcik") private var enabled = true
    @State private var example = "ich glaube, dass Ich recht habe. kommst du auch?"

    var body: some View {
        Form {
            Section("Noktalama düzeltici") {
                Toggle("Noktalama düzeltici açık", isOn: $enabled)
                LabeledContent("Kısayol", value: "⌃V")
                Text(HubSection.sentence.detail ?? "").foregroundStyle(.secondary)
            }
            Section("Dene") {
                TextEditor(text: $example).frame(minHeight: 70)
                Text(GermanSentenceFormatter.format(example)).textSelection(.enabled)
            }
        }
        .formStyle(.grouped)
        .scrollContentBackground(.hidden)
    }
}

struct GeneralToolPage: View {
    @ObservedObject var store: Store
    @ObservedObject private var updater = Updater.shared
    @ObservedObject private var ferdium = FerdiumFixer.shared
    @State private var updateStatus = ""
    @AppStorage(Raporlayici.ayarAnahtari) private var reportsEnabled = true

    var body: some View {
        Form {
            Section("Başlangıç") {
                Toggle("Oturum açılınca Gözcü’yü başlat", isOn: Binding(
                    get: { store.launchAtLogin }, set: { store.setLaunchAtLogin($0) }))
            }
            Section("Güncelleme") {
                LabeledContent("Kurulu sürüm", value: Updater.currentVersion)
                UpdateButton(always: true)
                Button("Güncellemeleri denetle") {
                    Task {
                        updateStatus = "Denetleniyor…"
                        updateStatus = await updater.check(manual: true)
                    }
                }
                if !updateStatus.isEmpty { Text(updateStatus).foregroundStyle(.secondary) }
            }
            Section("Ferdium") {
                Toggle("Telegram bildirimleri ve liste etiketleri", isOn: Binding(get: { ferdium.enabled }, set: { ferdium.enabled = $0 }))
                if !ferdium.statusText.isEmpty { Text(ferdium.statusText).foregroundStyle(.secondary) }
            }
            Section {
                Toggle("Hata raporlarını otomatik gönder (numara ve mesaj gönderilmez)", isOn: $reportsEnabled)
            }
        }
        .formStyle(.grouped)
        .scrollContentBackground(.hidden)
    }
}
