# Gözcü

Payda ekibi için sohbet yanında müşteri kartı, hazır yanıtlar ve kayıt aracı.
**Mac** (menü çubuğu) ve **Windows** (bildirim alanı) sürümleri aynı Payda kurallarını kullanır.

## Windows

1. [Releases](../../releases) sayfasından `Gozcu-Kurulum-<sürüm>.exe` dosyasını indir ve çalıştır.
   - Yönetici izni istemez.
   - Windows “Bilinmeyen yayımcı” derse **Ek bilgi → Yine de çalıştır** de; uygulama imzalı değil.
2. Saatin yanında Gözcü simgesi çıkar. Windows oturumu açılınca kendiliğinden başlar; bu tepsi menüsünden kapatılabilir.
3. Simgeye tıkla → **Payda** sekmesinde Payda e-posta ve şifrenle gir, projeni seç.
4. WhatsApp, Ferdium ya da tarayıcıda WhatsApp Web sohbeti açıkken sağ üstte müşteri kartı görünür:
   - **Geçmiş:** her alımda hangi hesap ve hangi banka, her görüşmede gördüğü banka.
   - **Kaydet…:** görüşme ya da satış.
     - Varsayılanlar: CHF; Belirtmedi · Görmedi · Göstermedim · Almadı.
     - Tutar girilince form satışa döner.
   - **Hazır metinler:** sohbette banka adı yazınca o bankanın IBAN'ı öne çıkar. **Kopyala** ile panoya alıp Ctrl+V ile yapıştırırsın.
   - **Hatırlatma:** bildirim yalnız ekleyen kişiye gelir.
   - **Ses:** metin, açık hesabın sesiyle seslendirilir. Dosya panoya kopyalanır, sohbette Ctrl+V ile eklenir.
   - **⚠ Engelle / Dolandırıcı:** işaret tüm hesaplarda geçerlidir. Kaldırmayı Payda yalnız yönetici ya da ortağa izin verir.
5. **Hazır Yanıtlar:** kısayolu yaz (ör. `/ziraat`), Gözcü onu metinle değiştirir.

**Gizlilik:**
- Gözcü mesaj içeriğini okumaz. Yalnız açık sohbetin başlığındaki numarayı ve senin kendi yazdıklarını, ipucu için bellekte tutar.
- Payda'ya yalnız sen bir düğmeye bastığında yazar.
- Oturum bilgin Windows şifrelemesiyle (DPAPI) saklanır.

## Geliştirme

| | Mac | Windows |
|---|---|---|
| Kaynak | `Sources/` (SwiftPM, Xcode gerekmez) | `windows/` (.NET 10, WPF) |
| Test | `scripts/kapi.sh` | `dotnet test windows/Gozcu.Core.Tests` |
| Paket | `scripts/build_app.sh`, `scripts/kur.sh` | GitHub Actions → `.github/workflows/windows.yml` |

Windows hattı her gönderimde şunları yapar:
- çekirdek testleri,
- tek dosyalık `Gozcu.exe` derlemesi,
- uygulama içi sınama (`Gozcu.exe --self-test <klasör>`):
  - UI Automation ile başlık okuma,
  - gerçek klavye olaylarıyla Hazır Yanıtlar,
  - pano,
  - başlangıç kaydı,
  - ekran görüntüleri,
- Inno Setup kurulum paketi ve sessiz kur/kaldır sınaması.

`v*` etiketi gönderilince paketler Releases sayfasına yüklenir.

Payda emülatörü (yalnız yerel, canlıya istek atmaz): `scripts/payda-emu/`.
