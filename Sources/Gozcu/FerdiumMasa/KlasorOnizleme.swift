import AVKit
import SwiftUI

/// Panelin içinde büyük önizleme (resim ya da video); ← → ile dosyalar arasında gezilir.
@MainActor
struct KlasorOnizleme: View {
    let url: URL
    @ObservedObject var gezgin: KlasorGezgini
    @State private var oynatici: AVPlayer?

    private var oge: KlasorOgesi? { gezgin.ogeler.first { $0.url == url } ?? KlasorOgesi.oku(url) }

    var body: some View {
        ZStack {
            Color.black.opacity(0.88)
            Group {
                switch oge?.tur {
                case .resim:
                    if let resim = NSImage(contentsOf: url) {
                        Image(nsImage: resim).resizable().aspectRatio(contentMode: .fit)
                    }
                case .video:
                    VideoPlayer(player: oynatici)
                default:
                    if let oge { KucukResim(oge: oge, boyut: 220) }
                }
            }
            .padding(.top, 44)
            .padding([.horizontal, .bottom], 12)
            VStack {
                HStack(spacing: 8) {
                    Text(url.lastPathComponent).font(.headline).lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Button { gezgin.komsu(-1) } label: { Image(systemName: "chevron.left") }.help("Önceki")
                    Button { gezgin.komsu(1) } label: { Image(systemName: "chevron.right") }.help("Sonraki")
                    Button("Kopyala") { gezgin.kopyala(url) }.help("Panoya kopyala; sohbette ⌘V ile ekle")
                    Button { gezgin.onizleme = nil } label: { Image(systemName: "xmark") }
                        .keyboardShortcut(.cancelAction)
                        .help("Kapat")
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .padding(10)
                .background(.ultraThinMaterial)
                Spacer()
            }
        }
        .onAppear(perform: hazirla)
        .onChange(of: url) { _, _ in hazirla() }
        .onDisappear { oynatici?.pause(); oynatici = nil }
    }

    private func hazirla() {
        oynatici?.pause()
        oynatici = oge?.tur == .video ? AVPlayer(url: url) : nil
    }
}
