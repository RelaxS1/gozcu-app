import AppKit
import GozcuCore
import SwiftUI
import UniformTypeIdentifiers

/// Klasör panelinin içeriği: hesabın adı, kırıntı yolu, küçük resimli dosya ızgarası ve önizleme.
@MainActor
struct KlasorPaneliView: View {
    @ObservedObject var masa: FerdiumMasasi
    @ObservedObject var gezgin: KlasorGezgini
    @State private var hedefUstunde = false

    var body: some View {
        VStack(spacing: 0) {
            ustCubuk
            ToolboxStyle.border.frame(height: 1)
            icerik
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            if let bilgi = gezgin.bilgi {
                Text(bilgi)
                    .font(.callout)
                    .padding(.vertical, 6)
                    .frame(maxWidth: .infinity)
                    .background(Color.green.opacity(0.18))
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .background(ToolboxStyle.canvas)
        .overlay {
            if hedefUstunde {
                RoundedRectangle(cornerRadius: 12).strokeBorder(Color.accentColor, lineWidth: 3).padding(4)
                    .allowsHitTesting(false)
            }
        }
        .overlay {
            if let onizleme = gezgin.onizleme {
                KlasorOnizleme(url: onizleme, gezgin: gezgin)
            }
        }
        .onDrop(of: [UTType.fileURL], isTargeted: $hedefUstunde, perform: birak)
        .animation(.easeOut(duration: 0.18), value: gezgin.bilgi)
    }

    // MARK: Üst çubuk

    private var ustCubuk: some View {
        HStack(spacing: 10) {
            // Windows Gezgini'ndeki gibi: Geri ve Üst klasör en solda.
            HStack(spacing: 2) {
                Button { gezgin.geri() } label: {
                    Image(systemName: "arrow.left").font(.system(size: 14, weight: .semibold)).frame(width: 30, height: 24)
                }
                .buttonStyle(.borderless)
                .keyboardShortcut("[", modifiers: .command)
                .disabled(!gezgin.klasor.geriVar)
                .help("Geri (farenin geri tuşu da çalışır)")
                .accessibilityLabel("Geri")
                simgeDugme("arrow.up", "Üst klasör") { gezgin.yukari() }
                    .disabled(gezgin.klasor.yol.count < 2)
            }
            hesapEtiketi
            kirinti
            Spacer(minLength: 6)
            HStack(spacing: 2) {
                simgeDugme("house", "Hesabın ana klasörü") { gezgin.kokeDon() }
                    .disabled(gezgin.konum == nil)
                simgeDugme("folder", "Finder'da aç") { if let konum = gezgin.konum { NSWorkspace.shared.open(konum) } }
                    .disabled(gezgin.konum == nil)
                simgeDugme(masa.sabit ? "pin.fill" : "pin", masa.sabit ? "Sabitlendi: yalnız Küçült kapatır" : "Masayı sabitle") {
                    masa.sabit.toggle()
                }
                .foregroundStyle(masa.sabit ? Color.orange : Color.primary)
                Button { masa.kucult() } label: {
                    Label("Küçült", systemImage: "arrow.down.right.and.arrow.up.left").labelStyle(.titleAndIcon)
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .help("Masayı küçült: Ferdium, çeviri ve klasör çekilir, yalnız hesap pencereciği kalır")
                .padding(.leading, 6)
            }
        }
        .padding(.leading, 8)
        .padding(.trailing, 12)
        .padding(.top, 10)
        .padding(.bottom, 8)
    }

    private var hesapEtiketi: some View {
        HStack(spacing: 6) {
            Circle().fill(renk(masa.aktifHesap)).frame(width: 9, height: 9)
            Text(masa.aktifHesap ?? "Hesap yok").font(.system(size: 13, weight: .semibold))
        }
        .padding(.horizontal, 9)
        .padding(.vertical, 4)
        .background(renk(masa.aktifHesap).opacity(0.18), in: Capsule())
        .accessibilityLabel("Açık hesap: \(masa.aktifHesap ?? "yok")")
    }

    private var kirinti: some View {
        let yol = gezgin.klasor.yol
        return HStack(spacing: 3) {
            ForEach(Array(yol.enumerated()), id: \.offset) { sira, url in
                if sira > 0 { Image(systemName: "chevron.right").font(.system(size: 9, weight: .bold)).foregroundStyle(.tertiary) }
                Button(sira == 0 ? url.lastPathComponent : url.lastPathComponent) { gezgin.ac(url) }
                    .buttonStyle(.plain)
                    .font(.system(size: 12, weight: sira == yol.count - 1 ? .semibold : .regular))
                    .foregroundStyle(sira == yol.count - 1 ? Color.primary : Color.secondary)
                    .lineLimit(1)
                    .truncationMode(.middle)
            }
        }
        .frame(maxWidth: 360, alignment: .leading)
    }

    private func simgeDugme(_ simge: String, _ ipucu: String, _ eylem: @escaping () -> Void) -> some View {
        Button(action: eylem) {
            Image(systemName: simge).frame(width: 26, height: 22)
        }
        .buttonStyle(.borderless)
        .help(ipucu)
        .accessibilityLabel(ipucu)
    }

    // MARK: İçerik

    @ViewBuilder private var icerik: some View {
        if let hesap = masa.aktifHesap {
            if gezgin.konum == nil {
                bosDurum("folder.badge.plus", "\(hesap) için klasör seçilmedi",
                         "Bu hesapta hangi klasörde olman gerektiğini bir kez seç; Ferdium'da bu hesaba her geçişte burası açılır.") {
                    Button("Klasör seç…") { masa.klasorSec(hesap) }.buttonStyle(.borderedProminent)
                }
            } else if gezgin.ogeler.isEmpty {
                bosDurum("tray", "Klasör boş", "Dosyaları buraya sürükleyip bırakırsan bu klasöre kopyalanır.") { EmptyView() }
            } else {
                izgara
            }
        } else {
            bosDurum("bubble.left.and.bubble.right", "Ferdium'da bir hesap aç",
                     "Klasör, Ferdium'da açık olan hesaba göre kendiliğinden değişir.") { EmptyView() }
        }
    }

    private var izgara: some View {
        ScrollView {
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 112, maximum: 160), spacing: 10)], spacing: 10) {
                ForEach(gezgin.ogeler) { oge in
                    KlasorHucresi(oge: oge, secili: gezgin.secili == oge.url)
                        .onTapGesture(count: 2) { cift(oge) }
                        .onTapGesture { gezgin.secili = oge.url }
                        .onDrag {
                            gezgin.secili = oge.url
                            let saglayici = NSItemProvider(object: oge.url as NSURL)
                            saglayici.suggestedName = oge.ad
                            return saglayici
                        }
                        .contextMenu { menu(oge) }
                }
            }
            .padding(12)
        }
    }

    @ViewBuilder private func menu(_ oge: KlasorOgesi) -> some View {
        if oge.klasorMu {
            Button("Aç") { gezgin.ac(oge.url) }
        } else {
            Button("Kopyala (sohbette ⌘V ile ekle)") { gezgin.kopyala(oge.url) }
            Button("Önizle") { gezgin.onizleme = oge.url }
            Button("Varsayılan uygulamada aç") { gezgin.varsayilanlaAc(oge.url) }
        }
        Divider()
        Button("Finder'da göster") { gezgin.finderdaGoster(oge.url) }
    }

    private func cift(_ oge: KlasorOgesi) {
        if oge.klasorMu { gezgin.ac(oge.url) } else { gezgin.secili = oge.url; gezgin.onizleme = oge.url }
    }

    private func bosDurum<D: View>(_ simge: String, _ baslik: String, _ aciklama: String,
                                   @ViewBuilder dugme: () -> D) -> some View {
        VStack(spacing: 10) {
            Image(systemName: simge).font(.system(size: 34, weight: .light)).foregroundStyle(.secondary)
            Text(baslik).font(.headline)
            Text(aciklama).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: 360)
            dugme()
        }
        .padding(24)
    }

    private func birak(_ saglayicilar: [NSItemProvider]) -> Bool {
        guard gezgin.konum != nil else { return false }
        for saglayici in saglayicilar {
            _ = saglayici.loadObject(ofClass: URL.self) { url, _ in
                guard let url else { return }
                DispatchQueue.main.async { MainActor.assumeIsolated { _ = gezgin.ekle([url]) } }
            }
        }
        return true
    }

    /// Hesap adından sabit bir renk (her hesap hep aynı renkte görünür).
    private func renk(_ hesap: String?) -> Color {
        guard let hesap else { return .gray }
        let renkler: [Color] = [.pink, .orange, .teal, .purple, .green, .blue, .indigo, .mint]
        let toplam = hesap.unicodeScalars.reduce(0) { ($0 &* 31 &+ Int($1.value)) & 0xFFFF }
        return renkler[toplam % renkler.count]
    }
}
