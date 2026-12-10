import SwiftUI

/// Izgarada bir dosya/klasör: küçük resim, video işareti ve ad.
struct KlasorHucresi: View {
    let oge: KlasorOgesi
    let secili: Bool

    var body: some View {
        VStack(spacing: 6) {
            ZStack(alignment: .bottomTrailing) {
                KucukResim(oge: oge, boyut: 100)
                    .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
                if oge.tur == .video {
                    Image(systemName: "play.circle.fill")
                        .font(.system(size: 18))
                        .foregroundStyle(.white, .black.opacity(0.55))
                        .padding(5)
                }
            }
            Text(oge.ad)
                .font(.system(size: 11))
                .lineLimit(2)
                .truncationMode(.middle)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 110)
        }
        .padding(6)
        .frame(maxWidth: .infinity)
        .background(secili ? ToolboxStyle.selection : Color.clear, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .contentShape(Rectangle())
        .help(oge.klasorMu ? "\(oge.ad) · çift tıkla: aç" : "\(oge.ad) · sohbete sürükle, çift tıkla: önizle")
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(oge.klasorMu ? "Klasör \(oge.ad)" : oge.ad)
    }
}
