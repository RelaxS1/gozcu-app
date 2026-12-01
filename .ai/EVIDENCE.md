# Evidence

## 22 Kasım 2026 — Kompakt başlangıç ve ortak izinler

- Gözcü 1.6.0 derlendi, kurulu paket ve yardımcılar deep/strict imza kontrolünden geçti. Kurulu kopyada Başlangıç ve İzinler görünümleri açıldı.
- Gözcü akış testleri 37/37 geçti. Paylaşılan yönlendiriciye doğrudan verilen test olayları `/merhaba` için ilk Enter ve bırakmayı tüketti. Sonraki Enter geçti. Sisteme gerçek olay gönderilmedi.
- OtoTıklayıcı'nın yalıtılmış ana uygulama adaptörü izin dönüşümü, tetik, bırakma, durdurma ve dinleyici kesintisinde doğrulandı. Hazır Yanıtlar ve OtoTıklayıcı'nın bağımsız derlemeleri de geçti.
- Kurulu Gözcü'de Erişilebilirlik ve Ekran Kaydı ön kontrolleri false. WindowServer'da canlı giriş ve ekran yakalama doğrulanmadı.

## 22 Kasım 2026 — Hazır Yanıtlar ve OtoTıklayıcı

- Gözcü 1.5.0 release paketi ve kurulu kopya `codesign --verify --deep --strict` kontrolünü geçti. Kurulu ikili ile son derlenen ikili aynı.
- Kurulu uygulamanın gerçek araç sayfalarını geçici yanıt kitaplığı ve AppKit'in kendi içerik görüntüsüyle doğruladık. Hazır Yanıtlar listesi ve düzenleyici yüklendi. OtoTıklayıcı tetik, çıktı, hız ve izin denetimlerini gösterdi.
- Var olan yanıt verisinin SHA-256 özeti kurulum öncesi ve sonrası aynı. Kurulu uygulama normal kitaplıkla açıldı.
- Gözcü çekirdek kontrolleri 155/155, gerçek süreçlerle akış kontrolleri 37/37. OtoTıklayıcı'nın yalıtılmış motor denemesinde ayar kalıcılığı, tetik eşleşmesi, basılı tut, aç/kapa ve durdurma doğrulandı. Bu deneme sisteme gerçek giriş göndermedi.
- `com.sami.gozcu` Erişilebilirlik durumu false olduğundan canlı klavye ve fare gönderimi doğrulanmadı. macOS izinleri değiştirilmedi.

Result: PARTIAL

Tarih: 2026-11-13 · kurulu Gözcü 1.3.0 · macOS 26.5.2 arm64 · Swift 6.3.3 / CLT.
Kapsam: tek Sami skill, mevcut çeviri/video araçlarını kopyalamadan Gözcü'ye gömme,
Alfred araması, ücretsiz Windscribe alternatifi ve uygulama yönlendirme hazırlığı.

## Commands
| Command | Exit | Evidence |
|---|---:|---|
| Sami `quick_validate.py` (uv ile geçici PyYAML) | 0 | Skill is valid; 6 MIT GitHub kaynağı, tek etkin Sami |
| Sami `context_map.py --self-test` | 0 | Duplicate/vendor/symlink/privacy/bounded scan geçti |
| `scripts/kapi.sh` | 0 | 171 çekirdek + 34 Store akış, launchd/process temizliği |
| `swiftc ... check_per_app_vpn_profile.swift` + fixture yürütme | 0 | Parse, komut yönergesi reddi, app sınırı, IPv4/IPv6, DNS korunumu, app symlink |
| `.tools/sing-box/sing-box check -c <fixture>` | 0 | Gerçek resmi 1.14.4 çekirdeği yapılandırmayı kabul etti, tünel başlatılmadı |
| `GozcuTunnel --lifecycle-self-test` / `--signal-self-test` | 0 | Gerçek sleep alt süreci stop ve SIGTERM'de reaped; ağ arayüzü yok |
| VideoKirpici `sh qa/gomulu_test.sh` | 0 | 11 kontrol; ayar koruma, preview temizliği, stale probe ve gerçek export sırasında pause |
| Video standalone release / birim / smoke / regresyon / kapanış | 0 | Alt ajan: 22 birim, 32 regresyon; gerçek HDR/SDR, iptal ve orphan/kısmi çıktı yok |
| EkranCeviriMac `testleri_calistir.sh` + `swift build` | 0 | Alt ajan: Swift kontrolleri ve 32/32 invariant; ortak kilit/menü/lifecycle |
| `scripts/build_app.sh` / `scripts/kur.sh --baslatma` | 0 | 1.3.0 /Applications, çeviri kaynak bundle ve ağ çekirdeği mevcut |
| `codesign --verify --deep --strict /Applications/Gozcu.app` | 0 | Yerel ad-hoc paket imzaları geçerli |
| `ffprobe` canlı UI çıktısı | 0 | 4.021333 sn, 640×360 video + audio stream |

## Real flows
- Computer Use: TextEdit'ten ⌘ Boşluk, kapalı kurulu Gözcü'yü başlattı; Gözcü Araması görünür ve
  native arama alanı first responder. Araçlar düğmesi gerçek birleşik hub penceresini açtı.
  Pencereye hedeflenen otomasyon tuşu WindowServer fiziksel tuş yolunun her katmanını ispatlamaz.
- Önceki 1.2.1 canlı kontrolleri: Cmd+A seçim, not→Notlar, sa→Saat/Safari, aşağı ok→Safari,
  Enter→Safari frontmost; native Services içinde Gözcü Araması ⌘ Boşluk açık.
- Kurulu 1.3.0 video sayfası → Dosya Seç → kendi 6 saniyelik sesli örneğimiz → önizleme,
  otomatik 2 saniye baş atlama → İşle ve Kaydet → Tamamlandı 1 video.
  Çıktı ffprobe ile 4.021333 saniye, 640×360 ve audio içeriyor. Girdi değişmedi.
- DNS/VPN sayfası Proton profil/uygulama kontrollerini gösterdi. Profil yokken Bağlan disabled.
  Düz metin dosyası içe aktarılınca anlamlı biçim hatası; geçersiz profil kaydedilmedi.
- Ekran Çeviri sayfasından Bölge seç ve çevir → gerçek Ekran Kaydı izni uyarısı.
  Kullanıcı ekran erişimi için işlem anı onayı verdi. Sistem Ayarları Gozcu kaydını açık gösteriyor,
  ancak eski imza/izin yenilemesinde sistem parolası penceresi çıktı. Kullanıcıya OS içinde tamamlama devredildi.
- Sistem Ayarları iCloud saklama alanının dolu olduğunu gösteriyor; cihazlar arası senkron kanıtı yok.

## Negative / failure paths
- Çekirdek/launchd testleri korunan süreç reddi, ölü PID, komut zaman aşımı, shell injection,
  journal çakışması ve gerçek geçici launchd izin ver/engelle/kaldır/geri al döngüsünü kapsar.
- WG parser: bozuk key, çoklu peer, büyük dosya, kötü IP/port, tekrar alan ve PostUp/PostDown reddi.
- VPN config: seçilmeyen süreç direct, ortak WebKit eklenmez, eksik IPv6 selected reject;
  TUN dns_mode disabled açık, DNS hijack yok. Symlink .app kanonik executable'a eşleşir.
- Root helper bağımsız inceleme sonrası ham engine JSON kabul etmez; validated WG'den tamamını üretir.
  Tor executable_path gibi modüller taşınamaz. Marker root yazısı dirfd/openat/O_EXCL/O_NOFOLLOW ile sınırlı.
  Normal sinyaller, owner PID/starttime kaybı ve stop, alt süreci kapatıp bekler.

## Cleanup / rollback verification
- Kalite kapısında test launchd ajanı ve sleep600 kurban süreçleri yok.
- Video testinin çıktı klasörü tercihi önceki değerine geri yazıldı; orijinal video/ayar kaynağı korunur.
- Canlı örnekler /tmp/gozcu-live-superapp içinde; çeviri testi bitince test penceresiyle temizlenecek.
- Gerçek VPN/root ağ yardımcısı hiç başlatılmadı; kullanıcının DNS/VPN ayarı değiştirilmedi.
- Eski bağımsız .app'ler değiştirilmedi; kaynak paketler aynı çekirdeği paylaşacak şekilde ayrıldı.
- Geri alma: kurulum scripti --kaldir; kullanıcı durumu/geri alma günlüğü korunur.

## Applicable gates
| Gate | Status | Evidence |
|---|---|---|
| Core behavior | PASS | 171 çekirdek + 34 Store, gerçek sing-box config check |
| Lifecycle | PASS | ortak modüller; preview/export ayırımı; helper stop/sinyal/owner; launchd cleanup |
| Security/privacy | PARTIAL | bağımsız root inceleme ve düzeltme; ham key/OCR log yok; gerçek root tünel henüz denenmedi |
| UX/accessibility | PARTIAL | hub/video/launcher/profil hata akışı CUA geçti; çeviri OS izin adımında |
| Platform-specific | PARTIAL | TCC parola bekleniyor; gerçek Proton profili ve oyun UDP testi yok; per-app DNS sağlanmıyor |
| Release/operations | PASS | 1.3.0 kurulu, deep/strict imza ve kaynaklar doğrulandı |

## Remaining risk / single external action
- Ekran Kaydı izni için açık macOS parola penceresini kullanıcı tamamlamalı. Parola paylaşılması istenmedi.
- Gerçek Proton Free .conf kullanıcı hesabından indirilmeli. Hesap/kimlik bilgisi olmadan gerçek çıkış,
  Roblox UDP ve hariç uygulama testi tamamlanamaz. Almanya Free değil; İsviçre havuzda.
- Bu sürüm seçili süreç VPN yolu hazırlar, uygulamaya özel DNS izolasyonu sağlamaz; Safari ortak WebKit
  süreçleri ayrıca doğrulanmalı. Bunlar tamamlandı olarak sunulmadı.
- iCloud kotası dolu; Notlar PDF attachment ve tüm cihazlarda senkron doğrulanmış değil.

## 18 Kasım 2026 — RobloxAc entegrasyonu (oyun korunarak)
- Sonuç PARTIAL: Gözcü1.4 kurulu; native2 düzeltme ve resmi Roblox güncellemesi pending.
  Kullanıcı ana ekranda oyunda olduğu için eski player/servis/proxy canlı kalmalıdır.
| Command | Exit | Evidence |
|---|---:|---|
| `scripts/kapi.sh` | 0 | 171 çekirdek +34 akış ve cleanup geçti |
| RobloxAc `swift build` / `swift run RobloxAccessChecks` | 0 | 14 native+deferred sözleşme (alt ajan, fixture süreçleri) |
| RobloxAc release build | 0 | RobloxAccessCLI2.0 üretildi |
| `scripts/build_app.sh` | 0 | Gözcü1.4, paketli native CLI ve ortak SpoofDPI config |
| `scripts/kur.sh --arka-planda` | 0 | App1.4 kurulu, pencere/odak almadan arka plan |
| `codesign --verify --deep --strict /Applications/Gozcu.app` | 0 | Kurulu paket geçerli |
| `RobloxAccessCLI stage-update --app <resmi paket>` | 0 | Kalıcı özel staging, oyun değişmedi |
| `RobloxAccessCLI apply-update` (aktif oyun) | 1 | Beklenen güvenli erteleme; kurulu uygulama değiştirilmedi |
| Paketli CLI `status --json` | 0 | activeVersion legacy, migrationPending true, pendingUpdateVersion0.748.0.7481526 |

- Kesin bulgular: mevcut bekçi/yerel proxy var ve TCP gerçekten üzerinden geçiyor. Eski komutlar
  ayrı PID dosyasını kontrol ettiği için start/stop/status gerçek servisi yönetmiyor; manuel açılış
  marker/config atlıyor ve bekçi tekrar açıyor. ps metniyle argv yeniden kurmak URI'ları bozabiliyor.
- Ağ: sistem DNS Roblox için filtrelenmiş IP veriyor; doğrudan bağlantı TLS/reset/zaman aşımı,
  aynı public URL'ler proxy üzerinden geçerli TLS ile cevap veriyor. Saat sorunu değil.
- Kurulu player0.745, cache0.747; resmi clientsettings metadata0.748.0.7481526. Bootstrap loglarında
  version-fetch timeout var. Ham auth/oyun/sohbet günlükleri dökülmedi.
- Güncel official ARM64 ZIP151312280bytes; CRC, tam vendor code signature, Team2CFABCH843 ve
  Apple anchor doğrulandı; kurulan aktif player bu aşamada değiştirilmedi.
- Tek yeni API: install/enable/disable/open/close/status. Aynı label+state klasörü, özel Unix IPC,
  listener/PID+starttime doğrulaması, on-demand motor; WARP veya global DNS/proxy değişikliği yok.
- Geçiş: imzalı payload private staging +0600 manifest; açık player her konumda ertelenir;
  atomic swap, backup ve rollback fixture'da geçti. Gözcü kapanış gözlemcisi+geçici timer pending'i uygular.
- CUA: Roblox screenshot/menu denemeleri zaman aşımına uğradı; uygulamanın takıldığı sonucu çıkarılmadı.
  Kullanıcı oyun oynadığını belirtti. Son salt-okunur envanter Roblox'u açık doğruladı; mevcut player,
  bekçi ve proxy PID'leri değişmedi. Yeni sürümle canlı giriş/UDP testi henüz yapılmadı.
- İkinci ekran: VG249Q3A id1 tercihi kaydedildi; ana ekrana pencere/odak verilmedi.
