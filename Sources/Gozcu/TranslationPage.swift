import SwiftUI

/// Ekran Çeviri sayfası: iki büyük eylem kartı ve ayarlar.
@MainActor
struct TranslationPage: View {
    @ObservedObject var hub: ToolHub
    @ObservedObject private var permissions: GozcuPermissions

    init(hub: ToolHub) {
        self.hub = hub
        _permissions = ObservedObject(wrappedValue: hub.permissions)
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageHeader(section: .translation) {
                    StatusPill(text: permissions.screenRecordingGranted ? "Hazır" : "Ekran kaydı izni gerekli",
                               kind: permissions.screenRecordingGranted ? .ok : .warning)
                }
                HStack(spacing: 16) {
                    action("Bölge seç ve çevir", "viewfinder", "Ekranda bir alan çiz; metin okunur ve çevirisi aynı yerde görünür.",
                           primary: true) { hub.startTranslation() }
                    action("Yazı çevir", "keyboard", "Önce metnin olduğu uygulamayı aç, sonra buradan yazıyı çevir.",
                           primary: false) { hub.startTranslation(typed: true) }
                }
                HStack(spacing: 10) {
                    Button { hub.showTranslationSettings() } label: { Label("Çeviri ayarları…", systemImage: "slider.horizontal.3") }
                    Button { hub.closeTranslation() } label: { Label("Ekrandaki çeviriyi kapat", systemImage: "xmark.circle") }
                    if !permissions.screenRecordingGranted {
                        Button("İzinleri aç") { hub.section = .permissions }
                    }
                }
                if !hub.translationError.isEmpty {
                    Label(hub.translationError, systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(.orange).textSelection(.enabled)
                }
            }
            .padding(Theme.pagePadding)
            .frame(maxWidth: 860, alignment: .leading)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .onAppear { permissions.refresh() }
    }

    private func action(_ title: String, _ symbol: String, _ detail: String, primary: Bool,
                        perform: @escaping () -> Void) -> some View {
        Button(action: perform) {
            VStack(alignment: .leading, spacing: 12) {
                Image(systemName: symbol).font(.system(size: 26, weight: .semibold))
                    .foregroundStyle(primary ? .white : HubSection.translation.tint)
                Text(title).font(.headline).foregroundStyle(primary ? .white : .primary)
                Text(detail).font(.caption).foregroundStyle(primary ? .white.opacity(0.85) : .secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .padding(20)
            .frame(maxWidth: .infinity, minHeight: 150, alignment: .topLeading)
            .background(
                RoundedRectangle(cornerRadius: Theme.corner, style: .continuous)
                    .fill(primary ? AnyShapeStyle(Theme.gradient(HubSection.translation.tint)) : AnyShapeStyle(Theme.cardFill))
            )
            .overlay(RoundedRectangle(cornerRadius: Theme.corner, style: .continuous).strokeBorder(Theme.cardStroke))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}
