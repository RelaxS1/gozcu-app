import AppKit
import GozcuCore
import SwiftUI

@MainActor
struct SamiBotView: View {
    @ObservedObject var controller: SamiBotController
    @State private var kaldirilacak: SamiCihaz?
    @State private var yeniAd = ""
    @State private var yeniKimlik = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageHeader(section: .samibot) { durumRozeti }
                if controller.imzaGecerli == false { imzaUyarisi }
                if !controller.anahtarVar { anahtarUyarisi }
                buCihazKarti
                onayliCihazlarKarti
                denemelerKarti
                elleEkleKarti
                if !controller.mesaj.isEmpty {
                    Text(controller.mesaj).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                }
                if !controller.hata.isEmpty {
                    Label(controller.hata, systemImage: "exclamationmark.triangle.fill")
                        .font(.callout).foregroundStyle(.orange).textSelection(.enabled)
                }
                Text("Sami Bot yalnız burada onayladığın cihazlarda çalışır. Onay, iCloud’daki imzalı bir dosyaya (SamiBot/onay.json) yazılır; bot onu Ed25519 imzasıyla doğrular. Gizli imza anahtarı yalnız bu Mac’te (Anahtar Zinciri); dosyayı kopyalayan biri geçerli onay üretemez. Bir cihazı kapattığında o cihazdaki bot en geç 2 dakika içinde durur ve yeniden başlamaz.")
                    .font(.caption).foregroundStyle(.tertiary)
            }
            .padding(Theme.pagePadding)
            .frame(maxWidth: 860, alignment: .leading)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .onAppear {
            controller.yukle()
            if yeniAd.isEmpty { yeniAd = controller.buCihazVarsayilanAd }
        }
        .confirmationDialog("Cihazın onayı kaldırılsın mı?",
                            isPresented: Binding(get: { kaldirilacak != nil },
                                                 set: { if !$0 { kaldirilacak = nil } }),
                            presenting: kaldirilacak) { cihaz in
            Button("Kaldır", role: .destructive) { controller.kaldir(cihaz.id) }
            Button("Vazgeç", role: .cancel) {}
        } message: { cihaz in
            Text("\(cihaz.isim) bundan sonra Sami Bot’u çalıştıramaz. Çalışan bot en geç 2 dakika içinde durur.")
        }
    }

    // MARK: - Durum

    @ViewBuilder private var durumRozeti: some View {
        if controller.buCihazOnayli {
            StatusPill(text: "Bu cihaz onaylı", kind: .ok)
        } else {
            StatusPill(text: "Bu cihaz onaysız", kind: .off)
        }
    }

    private var imzaUyarisi: some View {
        Label("iCloud’daki onay dosyasının imzası doğrulanamadı. Bir cihaz onaylayıp dosyayı yeniden imzalaman gerekebilir.",
              systemImage: "lock.trianglebadge.exclamationmark")
            .font(.callout).foregroundStyle(.orange).card(padding: 14)
    }

    private var anahtarUyarisi: some View {
        Label("Gizli imza anahtarı bu Mac’te bulunamadı (Anahtar Zinciri: com.sami.samibot.imza). Onaylama bu Mac’ten yapılamaz.",
              systemImage: "key.slash")
            .font(.callout).foregroundStyle(.orange).card(padding: 14)
    }

    // MARK: - Bu cihaz

    private var buCihazKarti: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Bu cihaz").font(.headline)
            HStack(spacing: 12) {
                Image(systemName: "desktopcomputer").font(.title2).foregroundStyle(HubSection.samibot.tint)
                VStack(alignment: .leading, spacing: 3) {
                    Text(controller.buCihazKayitli?.isim ?? controller.buCihazVarsayilanAd)
                        .font(.callout.weight(.semibold))
                    Text(controller.buCihazId.isEmpty ? "kimlik okunamadı" : controller.buCihazId)
                        .font(.caption).foregroundStyle(.tertiary).textSelection(.enabled)
                        .lineLimit(1).truncationMode(.middle)
                }
                Spacer(minLength: 8)
                if controller.buCihazOnayli {
                    Button("Onayı kaldır") { kaldirilacak = controller.buCihazKayitli }
                        .disabled(controller.busy)
                } else {
                    Button("Bu cihazı onayla") {
                        controller.buCihaziOnayla(isim: yeniAd.isEmpty ? controller.buCihazVarsayilanAd : yeniAd, gun: 0)
                    }
                    .buttonStyle(.borderedProminent).tint(HubSection.samibot.tint)
                    .disabled(controller.busy || controller.buCihazId.isEmpty || !controller.anahtarVar)
                }
            }
        }
        .card()
    }

    // MARK: - Onaylı cihazlar

    private var onayliCihazlarKarti: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("Onaylı cihazlar").font(.headline)
                Spacer()
                if controller.busy { ProgressView().controlSize(.small) }
            }
            if controller.cihazlar.isEmpty {
                Text("Henüz onaylı cihaz yok. Yukarıdan “Bu cihazı onayla” ile başla.")
                    .foregroundStyle(.secondary).font(.callout).padding(.vertical, 8)
            } else {
                VStack(spacing: 0) {
                    ForEach(Array(controller.cihazlar.enumerated()), id: \.element.id) { index, cihaz in
                        if index > 0 { Divider().padding(.leading, 4) }
                        satir(cihaz)
                    }
                }
            }
        }
        .card()
    }

    private func satir(_ cihaz: SamiCihaz) -> some View {
        let buCihaz = cihaz.id == controller.buCihazId
        return HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(cihaz.isim).font(.callout.weight(.semibold))
                    if buCihaz {
                        Text("bu cihaz").font(.caption2.weight(.medium))
                            .padding(.horizontal, 6).padding(.vertical, 1)
                            .background(Theme.subtleFill, in: Capsule()).foregroundStyle(.secondary)
                    }
                }
                Text(cihaz.id).font(.caption).foregroundStyle(.tertiary)
                    .lineLimit(1).truncationMode(.middle).textSelection(.enabled)
            }
            Spacer(minLength: 8)
            sureRozeti(cihaz)
            Button { kaldirilacak = cihaz } label: {
                Image(systemName: "minus.circle").foregroundStyle(.secondary)
            }
            .buttonStyle(.plain).help("Onayı kaldır")
            .accessibilityLabel("\(cihaz.isim) onayını kaldır")
            .disabled(controller.busy || !controller.anahtarVar)
        }
        .padding(.vertical, 9)
    }

    @ViewBuilder private func sureRozeti(_ cihaz: SamiCihaz) -> some View {
        if cihaz.suresiz {
            StatusPill(text: "Süresiz", kind: .ok)
        } else if cihaz.gecerli() {
            let kalanGun = max(0, Int((Double(cihaz.bitis) - Date().timeIntervalSince1970) / 86_400))
            StatusPill(text: "\(kalanGun) gün", kind: .info)
        } else {
            StatusPill(text: "Süresi doldu", kind: .warning)
        }
    }

    // MARK: - İzinsiz denemeler

    private var denemelerKarti: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("İzinsiz denemeler").font(.headline)
                if !controller.denemeler.isEmpty {
                    Text("\(controller.denemeler.count)").font(.caption2.weight(.semibold))
                        .padding(.horizontal, 6).padding(.vertical, 1)
                        .background(Color.orange.opacity(0.15), in: Capsule()).foregroundStyle(.orange)
                }
                Spacer()
                Button { controller.yukle() } label: { Image(systemName: "arrow.clockwise") }
                    .buttonStyle(.plain).help("Yenile").accessibilityLabel("Denemeleri yenile")
            }
            if controller.denemeler.isEmpty {
                Text("Henüz deneme yok.").foregroundStyle(.secondary).font(.callout).padding(.vertical, 8)
            } else {
                VStack(spacing: 0) {
                    ForEach(Array(controller.denemeler.enumerated()), id: \.element.id) { index, deneme in
                        if index > 0 { Divider().padding(.leading, 30) }
                        denemeSatiri(deneme)
                    }
                }
                Text("Yalnız aynı iCloud hesabındaki cihazlardan gelen denemeler görünür; tamamen yabancı bir makine Sami’nin iCloud’una yazamaz.")
                    .font(.caption).foregroundStyle(.tertiary)
            }
        }
        .card()
    }

    private func denemeSatiri(_ d: SamiDeneme) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: "exclamationmark.shield").foregroundStyle(.orange).font(.body).frame(width: 18)
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(d.bilgisayar.isEmpty ? "bilinmeyen cihaz" : d.bilgisayar).font(.callout.weight(.semibold))
                    if !d.kullanici.isEmpty {
                        Text(d.kullanici).font(.caption).foregroundStyle(.secondary)
                    }
                    if !d.sebep.isEmpty {
                        Text(d.sebep).font(.caption2.weight(.medium))
                            .padding(.horizontal, 6).padding(.vertical, 1)
                            .background(Color.orange.opacity(0.12), in: Capsule()).foregroundStyle(.orange)
                    }
                }
                let altSatir = [d.zaman, d.ip, d.model, d.surum.isEmpty ? "" : "sürüm \(d.surum)", d.saatDilimi]
                    .filter { !$0.isEmpty }.joined(separator: "  ·  ")
                if !altSatir.isEmpty {
                    Text(altSatir).font(.caption).foregroundStyle(.tertiary)
                        .textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, 9)
    }

    // MARK: - Elle cihaz ekle

    private var elleEkleKarti: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Başka bir cihaz ekle").font(.headline)
            Text("Başka bir Mac’i onaylamak için o Mac’in kimliğini (IOPlatformUUID) buraya gir. İlgili Mac’te Terminal’de: ioreg -rd1 -c IOPlatformExpertDevice | grep IOPlatformUUID")
                .font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
            HStack(spacing: 10) {
                TextField("Ad (örn. Sami iMac)", text: $yeniAd).textFieldStyle(.roundedBorder).frame(maxWidth: 200)
                TextField("Cihaz kimliği (UUID)", text: $yeniKimlik).textFieldStyle(.roundedBorder)
                Button("Onayla") {
                    controller.onayla(id: yeniKimlik, isim: yeniAd, gun: 0)
                    if controller.hata.isEmpty { yeniKimlik = "" }
                }
                .buttonStyle(.borderedProminent).tint(HubSection.samibot.tint)
                .disabled(controller.busy || yeniKimlik.trimmingCharacters(in: .whitespaces).isEmpty || !controller.anahtarVar)
            }
        }
        .card()
    }
}
