# Gözcü raporları — protokol

Gözcü (Windows ve Mac) bir sorun olduğunda teknik tanı bilgisini kendiliğinden gönderir. Kullanıcıya pencere/balon gösterilmez.
Okuma ve tanı isteme yalnız geliştiricinin bilgisayarından, `scripts/raporlar.py` ile (firebase CLI oturumu) yapılır.

- Sunucu: Firebase Realtime Database, proje `gozcu-raporlar`, konum europe-west1 (ücretsiz Spark planı; kötüye kullanımda fatura çıkmaz, yalnız kota dolar)
- Adres: `https://gozcu-raporlar-default-rtdb.europe-west1.firebasedatabase.app`
- Kurallar: `raporlar/database.rules.json` → `cd raporlar && firebase deploy --only database`
  - istemci yalnız YENİ rapor yazar (`PUT /raporlar/{id}.json`), var olanı ezemez, hiçbir raporu okuyamaz
  - istemci yalnız kendi komut kaydını okuyabilir (`GET /komutlar/{kurulum}.json`, `GET /komutlar/hepsi.json`); liste okunamaz, yazılamaz

## Rapor

`PUT {adres}/raporlar/{id}.json`, gövde JSON. `id`: en çok 40 karakter, `[A-Za-z0-9-]` (öneri: `{kurulumun ilk 8'i}-{unix ms}-{rastgele 4}`).
Kurala uymayan alan ya da fazla alan → 401 (rapor atılır, yeniden denenmez).

| alan | zorunlu | içerik |
|---|---|---|
| `tur` | ✓ | `cokme` · `hata` · `eksik` · `nabiz` · `tani` |
| `platform` | ✓ | `windows` · `mac` |
| `surum` | ✓ | `3.4.0+bf961ae` (sürüm + kısa commit), ≤ 64 |
| `kurulum` | ✓ | kuruluma özgü rastgele kimlik (UUID, ilk açılışta üretilir, diskte tutulur), ≤ 40 |
| `zaman` | ✓ | her zaman `{".sv":"timestamp"}` (sunucu saati) |
| `ozet` | ✓ | tek satır, ≤ 500 |
| `cihaz` | | bilgisayar adı, ≤ 64 |
| `os` | | `Windows 10.0.26100` · `macOS 15.5`, ≤ 120 |
| `olay` | | olayın yerel saati (ISO 8601), kuyrukta bekleyen raporlar için, ≤ 40 |
| `imza` | | gruplama anahtarı: `alan/olay` + rakamları `#` yapılmış ileti, ≤ 200 |
| `iz` | | son olaylar (maskelenmiş günlük satırları + Payda okuma olayları), sondan kırpılır, ≤ 90 000 |
| `ek` | | JSON metni (sayaçlar, açık araçlar, tanı dökümü…), ≤ 25 000 |
| `sayi` | | bu imzanın son rapordan beri kaç kez görüldüğü |
| `istek` | | `tani` raporunda yanıtlanan komutun `id`'si |

### Türler

- `cokme`: yakalanmamış hata / çökme (Windows: .NET işleyicileri; Mac: bir sonraki açılışta `~/Library/Logs/DiagnosticReports/Gozcu*.ips`)
- `hata`: günlüğe yazılan hata satırları (okunamadı, yazılamadı, başarısız, beklenmeyen…)
- `eksik`: iş görmeyen özellik (Payda başlığı okunamıyor, açık hesap belirlenemiyor, okuma çok yavaş…)
- `nabiz`: açılışta (sürüm değiştiyse ya da son nabızdan 20 saat geçtiyse) ve 24 saatte bir: sürüm, çalışma süresi, sayaçlar
- `tani`: komutla istenen tam döküm (son günlük, Payda tanı dökümü, ayar özeti)

## Gizlilik (istemci göndermeden önce)

- 6 ve daha çok rakamlı diziler (`+`, boşluk, `-`, `(`, `)`, `.` ayraçlı) → `…` + son 2 rakam
- e-posta adresleri → `e-posta`
- mesaj metni, ses metni, kişi adı, sohbet içeriği HİÇ gönderilmez (günlükler zaten yazmaz; Payda izleri yalnız "ad var/yok" der)
- ekran görüntüsü yok, tuş kaydı yok

## Sınırlar (kuruluma göre)

- `hata`: aynı imza 6 saatte en çok 1 (arada görülenler `sayi` ile sayılır)
- `eksik`: aynı imza 1 saatte en çok 1
- `cokme`: günde en çok 10
- toplam: günde en çok 60 rapor (nabız ve tanı dahil)
- gönderilemeyen rapor diske yazılır (en çok 50 dosya, en eskisi silinir), 2 dakikada bir yeniden denenir
  - 2xx → silinir · 400/401/403 → silinir (kural reddi ya da zaten var) · ağ hatası/5xx → kalır

## Komut (veri çekme)

İstemci 2 dakikada bir `GET /komutlar/{kurulum}.json` ve `GET /komutlar/hepsi.json` okur. Yanıt `{"id":"…","istek":"tani"}` ise
ve `id` son işlenen değilse bir `tani` raporu gönderir (`istek` = id) ve id'yi diske yazar. Geliştirici: `scripts/raporlar.py cek`.

## Kapatma ve sınama

- Ayar: "Hata raporlarını otomatik gönder" (varsayılan açık).
- `GOZCU_RAPOR_ADRESI=kapali` → raporlayıcı hiç çalışmaz. Başka bir değer → adres yerine geçer (sınamada yerel sahte sunucu).
- `GITHUB_ACTIONS=true` iken `GOZCU_RAPOR_ADRESI` verilmemişse raporlayıcı kapalıdır (CI gerçek sunucuya yazmaz).
- Raporlayıcı yalnız uygulama normal açıldığında başlar; sınama/araç kipleri (`--self-test`, `--akis-sinamasi`…) başlatmaz.
