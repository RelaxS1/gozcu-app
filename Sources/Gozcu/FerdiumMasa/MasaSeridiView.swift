import AppKit
import GozcuCore
import SwiftUI

/// Hesap pencereciğinin içeriği: başlık (Ferdium, özet, "Masayı aç") ve her hesap için ad + okunmamış sayısı.
/// Hesaba tıklayınca masa o hesapla açılır.
@MainActor
struct MasaSeridiView: View {
    @ObservedObject var masa: FerdiumMasasi
    @ObservedObject var bicim: SeritBicimi
    let surukle: (Bool) -> Void

    private static let simge: NSImage = {
        let yol = NSWorkspace.shared.urlForApplication(withBundleIdentifier: FerdiumMasasi.ferdiumKimligi)?.path
        return yol.map { NSWorkspace.shared.icon(forFile: $0) } ?? NSImage(systemSymbolName: "bubble.left.and.bubble.right",
                                                                         accessibilityDescription: nil) ?? NSImage()
    }()

    private var yeniVar: Bool { masa.toplamOkunmamis > 0 || masa.yeniNokta }
    private var ozet: String {
        masa.toplamOkunmamis > 0 ? "\(masa.toplamOkunmamis) yeni ileti" : masa.yeniNokta ? "yeni ileti var" : "yeni ileti yok"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            baslik
            if masa.hesaplar.isEmpty {
                Text(masa.ferdiumCalisiyor ? "Hesaplar okunuyor…" : "Ferdium kapalı")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
            } else {
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: 3), spacing: 6) {
                    ForEach(masa.hesaplar) { hucre($0) }
                }
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 9)
        .frame(width: bicim.genislik, alignment: .leading)
        .background(VisualEffectBackground(material: .hudWindow))
        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous)
            .strokeBorder(yeniVar ? Color.red.opacity(0.75) : Color.white.opacity(0.12), lineWidth: yeniVar ? 1.5 : 1))
    }

    private var baslik: some View {
        HStack(spacing: 7) {
            if !bicim.bagli {
                Image(systemName: "line.3.horizontal")
                    .font(.system(size: 10, weight: .bold))
                    .foregroundStyle(.tertiary)
                    .frame(width: 14, height: 20)
                    .contentShape(Rectangle())
                    .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global)
                        .onChanged { _ in surukle(false) }
                        .onEnded { _ in surukle(true) })
                    .help("Sürükle")
            }
            Image(nsImage: Self.simge).resizable().frame(width: 18, height: 18)
            Text("Ferdium").font(.system(size: 13, weight: .semibold))
            Text(ozet)
                .font(.system(size: 12, weight: yeniVar ? .semibold : .regular))
                .foregroundStyle(yeniVar ? Color(red: 1, green: 0.45, blue: 0.42) : Color.secondary)
                .lineLimit(1)
            Spacer(minLength: 4)
            Button { masa.seritTiklandi() } label: {
                Text("Masayı aç")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 9)
                    .padding(.vertical, 4)
                    .background(Capsule().fill(Color(red: 0.05, green: 0.62, blue: 0.56)))
            }
            .buttonStyle(.plain)
            .help("Ferdium, çeviri ve klasörü yan ekranda aç")
        }
    }

    private func hucre(_ hesap: FerdiumHesap) -> some View {
        let yeni = hesap.okunmamis > 0 || hesap.nokta
        let acik = hesap.ad == masa.aktifHesap
        return Button { masa.seritTiklandi(hesap: hesap.ad) } label: {
            HStack(spacing: 4) {
                Text(hesap.ad)
                    .font(.system(size: 12, weight: yeni ? .semibold : .regular))
                    .foregroundStyle(yeni ? Color.primary : Color.secondary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.75)
                    .truncationMode(.tail)
                Spacer(minLength: 2)
                sayi(hesap)
            }
            .padding(.horizontal, 6)
            .frame(height: 26)
            .background(RoundedRectangle(cornerRadius: 7, style: .continuous)
                .fill(yeni ? Color.red.opacity(0.22) : Color.white.opacity(0.06)))
            .overlay(RoundedRectangle(cornerRadius: 7, style: .continuous)
                .strokeBorder(acik ? Color.white.opacity(0.45) : Color.clear))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help("\(hesap.ad): masayı bu hesapla aç")
        .accessibilityLabel("\(hesap.ad): " + (hesap.okunmamis > 0 ? "\(hesap.okunmamis) yeni ileti" : hesap.nokta ? "yeni ileti var" : "yeni ileti yok"))
    }

    @ViewBuilder private func sayi(_ hesap: FerdiumHesap) -> some View {
        if hesap.okunmamis > 0 || hesap.nokta {
            Text(hesap.okunmamis > 0 ? "\(hesap.okunmamis)" : "•")
                .font(.system(size: 11, weight: .bold))
                .foregroundStyle(.white)
                .frame(minWidth: 18, minHeight: 17)
                .padding(.horizontal, hesap.okunmamis > 9 ? 3 : 0)
                .background(Capsule().fill(Color.red))
        } else {
            Text("0")
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(.tertiary)
                .frame(minWidth: 12)
        }
    }
}
