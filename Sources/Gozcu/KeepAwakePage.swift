import GozcuCore
import SwiftUI

/// "Sürekli açık" sayfası: tek büyük anahtar + şu anki durum.
@MainActor
struct KeepAwakePage: View {
    @ObservedObject private var awake = KeepAwake.shared
    @State private var problem: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            PageHeader(section: .awake) { KeepAwakeBadge(awake: awake) }
            VStack(alignment: .leading, spacing: 14) {
                Toggle(isOn: Binding(get: { awake.isOn }, set: change)) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text("Sürekli açık").font(.system(size: 17, weight: .semibold))
                        Text(awake.isOn ? "Mac uyumuyor. Ekran kararabilir, ekran koruyucu açılabilir; işler sürer."
                                        : "Kapalı. Mac boşta kalınca her zamanki gibi uyur.")
                            .font(.callout).foregroundStyle(awake.isOn ? Color.green : .secondary)
                    }
                }
                .toggleStyle(.switch)
                .tint(.green)
                .controlSize(.large)
                if let problem { Text(problem).font(.callout).foregroundStyle(.red) }
            }
            .padding(18)
            .background(ToolboxStyle.card, in: RoundedRectangle(cornerRadius: CGFloat(ToolboxStyle.layout.radius)))
            .overlay(RoundedRectangle(cornerRadius: CGFloat(ToolboxStyle.layout.radius))
                .strokeBorder(awake.isOn ? Color.green.opacity(0.6) : ToolboxStyle.border))
            VStack(alignment: .leading, spacing: 6) {
                Text("Bilmen gerekenler").font(.headline)
                Text("• Seçim hatırlanır; Gözcü açılınca kaldığı gibi uygulanır.")
                Text("• Gözcü kapanırsa engel kalkar ve Mac yine uyuyabilir.")
                Text("• Sistem ayarları değişmez. Menü çubuğundaki dürbüne sağ tıklayınca da aynı anahtar var.")
            }
            .font(.callout).foregroundStyle(.secondary)
            Spacer(minLength: 0)
        }
        .padding(Theme.pagePadding)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private func change(_ on: Bool) {
        problem = KeepAwake.shared.set(on) ? nil : "macOS uyku engelini kabul etmedi; Mac her zamanki gibi uyuyabilir."
    }
}
