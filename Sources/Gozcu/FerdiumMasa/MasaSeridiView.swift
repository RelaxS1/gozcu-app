import AppKit
import GozcuCore
import SwiftUI

/// Şeridin içeriği: Ferdium simgesi, okunmamışı olan hesaplar (yoksa "yeni ileti yok"), tıklayınca masa.
@MainActor
struct MasaSeridiView: View {
    @ObservedObject var masa: FerdiumMasasi
    let surukle: (Bool) -> Void

    private static let simge: NSImage = {
        let yol = NSWorkspace.shared.urlForApplication(withBundleIdentifier: FerdiumMasasi.ferdiumKimligi)?.path
        return yol.map { NSWorkspace.shared.icon(forFile: $0) } ?? NSImage(systemSymbolName: "bubble.left.and.bubble.right",
                                                                         accessibilityDescription: nil) ?? NSImage()
    }()

    private var bekleyen: [FerdiumHesap] { masa.hesaplar.filter { $0.okunmamis > 0 || $0.nokta } }

    var body: some View {
        HStack(spacing: 0) {
            Image(systemName: "line.3.horizontal")
                .font(.system(size: 9, weight: .bold))
                .foregroundStyle(.tertiary)
                .frame(width: 16, height: 26)
                .contentShape(Rectangle())
                .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global)
                    .onChanged { _ in surukle(false) }
                    .onEnded { _ in surukle(true) })
                .help("Şeridi sürükle")
            Button(action: masa.seritTiklandi) {
                HStack(spacing: 7) {
                    Image(nsImage: Self.simge).resizable().frame(width: 16, height: 16)
                    if bekleyen.isEmpty {
                        Text(masa.toplamOkunmamis > 0 ? "\(masa.toplamOkunmamis) yeni ileti" : masa.yeniNokta ? "Yeni ileti var" : "Yeni ileti yok")
                            .foregroundStyle(masa.toplamOkunmamis > 0 || masa.yeniNokta ? Color.primary : Color.secondary)
                    } else {
                        ForEach(bekleyen) { hesap in
                            HStack(spacing: 4) {
                                Text(hesap.ad).fontWeight(hesap.ad == masa.sonBildirim ? .bold : .medium)
                                if hesap.okunmamis > 0 {
                                    Text("\(hesap.okunmamis)")
                                        .font(.system(size: 10, weight: .bold))
                                        .foregroundStyle(.white)
                                        .padding(.horizontal, 5)
                                        .padding(.vertical, 1)
                                        .background(Capsule().fill(Color.red))
                                } else {
                                    Circle().fill(Color.red).frame(width: 7, height: 7)
                                }
                            }
                        }
                    }
                }
                .font(.system(size: 12, weight: .medium))
                .padding(.trailing, 11)
                .padding(.vertical, 5)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help("Ferdium Masası'nı aç")
            .accessibilityLabel(bekleyen.isEmpty ? "Ferdium: yeni ileti yok" : "Ferdium: " + bekleyen.map { $0.okunmamis > 0 ? "\($0.ad) \($0.okunmamis)" : "\($0.ad) yeni" }.joined(separator: ", "))
        }
        .fixedSize()
        .background(VisualEffectBackground(material: .hudWindow))
        .overlay(Capsule().strokeBorder(bekleyen.isEmpty ? Color.white.opacity(0.12) : Color.red.opacity(0.7)))
        .clipShape(Capsule())
    }
}
