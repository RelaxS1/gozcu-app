import AppKit
import GozcuCore
import SwiftUI

/// "Ferdium Masası" sayfası: aç/kapat, ekran, hesap klasörleri, Safari çevirileri.
@MainActor
struct FerdiumMasasiPage: View {
    @ObservedObject var masa: FerdiumMasasi

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageHeader(section: .masa) { durumHapi }
                anaKart
                if masa.ayarlar.acik { hesapKarti; ceviriKarti }
                nasilKarti
                Text("Gözcü Ferdium'dan yalnız açık hesabın adını (pencere başlığı) ve kenar çubuğundaki okunmamış sayılarını okur; mesajları okumaz. Pencereleri yalnız masa açıkken yan ekranda dizer; klasörlere yalnız sen bir dosya bırakınca kopya yazar.")
                    .font(.caption).foregroundStyle(.tertiary)
            }
            .padding(Theme.pagePadding)
            .frame(maxWidth: 860, alignment: .leading)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    @ViewBuilder private var durumHapi: some View {
        if !masa.ayarlar.acik { StatusPill(text: "Kapalı", kind: .off) }
        else if !masa.ferdiumCalisiyor { StatusPill(text: "Ferdium kapalı", kind: .warning) }
        else { StatusPill(text: masa.hal == .calisma ? "Masa açık" : "Pencerecikte bekliyor", kind: .ok) }
    }

    private var anaKart: some View {
        VStack(alignment: .leading, spacing: 14) {
            Toggle(isOn: $masa.ayarlar.acik) {
                VStack(alignment: .leading, spacing: 3) {
                    Text("Ferdium Masası").font(.system(size: 17, weight: .semibold))
                    Text(masa.ayarlar.acik
                         ? "Açık. Ferdium açıkken yan ekranda çalışır."
                         : "Kapalı. Açınca Ferdium yan ekranda şeride iner; yeni ileti gelince masa öne gelir.")
                        .font(.callout).foregroundStyle(masa.ayarlar.acik ? Color.green : .secondary)
                }
            }
            .toggleStyle(.switch)
            .tint(.green)
            .controlSize(.large)
            if masa.ayarlar.acik {
                Toggle("Yeni ileti gelince masayı öne getir", isOn: $masa.ayarlar.bildirimdeAc)
                Picker("Ekran", selection: Binding(get: { masa.ayarlar.ekranAdi ?? "" },
                                                   set: { masa.ayarlar.ekranAdi = $0.isEmpty ? nil : $0 })) {
                    Text("Otomatik (yan ekran\(masa.masaEkrani.map { ": \($0.localizedName)" } ?? ""))").tag("")
                    ForEach(NSScreen.screens, id: \.localizedName) { ekran in
                        Text(ekran.localizedName).tag(ekran.localizedName)
                    }
                }
                .frame(maxWidth: 420)
                HStack(spacing: 10) {
                    Button("Masayı şimdi göster") { masa.simdiGoster() }
                        .buttonStyle(.borderedProminent).tint(.purple)
                        .disabled(!masa.ferdiumCalisiyor || masa.hal == .calisma)
                    Button("Küçült") { masa.kucult() }.disabled(masa.hal != .calisma)
                    Button("Düzeni varsayılana döndür") { masa.duzeniSifirla() }
                        .disabled(masa.ayarlar.duzen == nil)
                        .help("Pencereleri elle büyütüp küçülttüysen masa o düzeni hatırlar; bu düğme varsayılana döndürür.")
                }
                if !masa.sonOlay.isEmpty {
                    Text("Son olay: \(masa.sonOlay)").font(.caption).foregroundStyle(.secondary)
                }
            }
        }
        .padding(18)
        .background(ToolboxStyle.card, in: RoundedRectangle(cornerRadius: CGFloat(ToolboxStyle.layout.radius)))
        .overlay(RoundedRectangle(cornerRadius: CGFloat(ToolboxStyle.layout.radius))
            .strokeBorder(masa.ayarlar.acik ? Color.green.opacity(0.6) : ToolboxStyle.border))
    }

    /// Ferdium'daki hesaplar (kenar çubuğundan) ve klasörü seçilmiş eski hesaplar.
    private var hesapAdlari: [String] {
        var adlar = masa.hesaplar.map(\.ad)
        for ad in masa.ayarlar.klasorler.keys.sorted() where !adlar.contains(ad) { adlar.append(ad) }
        return adlar
    }

    private var hesapKarti: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Hesap klasörleri").font(.headline)
            Text("Her hesap için bir kez seç. Ferdium'da hangi hesaptaysan masadaki klasör o hesabınki olur; hesap içinde alt klasörlerde gezebilirsin, başka hesaba geçince o hesabın klasörüne atlar.")
                .font(.callout).foregroundStyle(.secondary)
            if hesapAdlari.isEmpty {
                Text(masa.ferdiumCalisiyor ? "Ferdium'un hesap listesi okunuyor…" : "Ferdium açılınca hesapları burada görünür.")
                    .font(.callout).foregroundStyle(.tertiary)
            }
            ForEach(hesapAdlari, id: \.self) { ad in
                HStack(spacing: 10) {
                    HStack(spacing: 6) {
                        Text(ad).font(.system(size: 13, weight: .semibold))
                        if let sayi = masa.hesaplar.first(where: { $0.ad == ad })?.okunmamis, sayi > 0 {
                            Text("\(sayi)").font(.caption2.bold()).foregroundStyle(.white)
                                .padding(.horizontal, 5).background(Capsule().fill(Color.red))
                        }
                        if masa.aktifHesap == ad { Text("açık").font(.caption).foregroundStyle(.green) }
                    }
                    .frame(width: 150, alignment: .leading)
                    if let yol = masa.ayarlar.klasorler[ad] {
                        Text((yol as NSString).abbreviatingWithTildeInPath)
                            .font(.callout).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                        Spacer()
                        Button("Değiştir") { masa.klasorSec(ad) }
                        Button("Kaldır") { masa.klasoruKaldir(ad) }
                    } else {
                        Text("Klasör seçilmedi").font(.callout).foregroundStyle(.tertiary)
                        Spacer()
                        Button("Klasör seç…") { masa.klasorSec(ad) }.buttonStyle(.borderedProminent)
                    }
                }
                .padding(.vertical, 2)
            }
        }
        .card()
    }

    private var ceviriKarti: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Çeviri (Safari)").font(.headline)
            Text("Ferdium açılınca Safari'de Google Çeviri ve Supertext tek pencerede sekme olarak açık olur; zaten açık bir pencere varsa o kullanılır. Masa açılınca bu pencere yan ekranda yerine gelir, şeride inince Dock'a çekilir. Diğer Safari pencerelerine dokunulmaz.")
                .font(.callout).foregroundStyle(.secondary)
            ForEach(masa.ayarlar.ceviriAdresleri.indices, id: \.self) { sira in
                TextField("Adres", text: Binding(get: { masa.ayarlar.ceviriAdresleri[sira] },
                                                 set: { masa.ayarlar.ceviriAdresleri[sira] = $0 }))
                    .textFieldStyle(.roundedBorder)
                    .font(.callout)
            }
            HStack {
                Button("Çeviri penceresini şimdi aç") { masa.ceviriyiSimdiAc() }
                if masa.ayarlar.ceviriAdresleri != MasaAyarlari.varsayilanCeviriAdresleri {
                    Button("Varsayılan adresler") { masa.ayarlar.ceviriAdresleri = MasaAyarlari.varsayilanCeviriAdresleri }
                }
                if !masa.ceviriDurumu.isEmpty { Text(masa.ceviriDurumu).font(.caption).foregroundStyle(.secondary) }
            }
        }
        .card()
    }

    private var nasilKarti: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Nasıl çalışır").font(.headline)
            Text("• Sakin: Payda kartının altında (kart yoksa yan ekranın sağ üstünde) hesap pencereciği durur: her hesap ve yanında yeni ileti sayısı. Ferdium gizli ama çalışıyor; bildirimler gelir.")
            Text("• Yeni ileti gelince masa açılır ve Ferdium iletinin geldiği hesaba kendiliğinden geçer (Ferdium'un Servisler menüsüyle; pencereye tıklanmaz). Pencerecikte bir hesaba tıklarsan masa o hesapla açılır. Klavye olduğu yerde kalır.")
            Text("• Masa açıkken başka hesaplara gelen iletiler hesabı değiştirmez. Ferdium, çeviri, klasör ve pencerecik dışında herhangi bir yere tıklayınca (menü çubuğu ve Dock hariç) masa pencereciğe iner; OtoTıklayıcı'nın tıkları sayılmaz. Sabitle (raptiye) ile yalnız Küçült kapatır.")
            Text("• Klasörde gezerken sol üstteki ← ya da farenin geri tuşu bir önceki klasöre döner. Dosyayı sohbete sürükle ya da sağ tık › Kopyala, sohbette ⌘V. Çift tık büyük önizleme.")
        }
        .font(.callout).foregroundStyle(.secondary)
    }
}
