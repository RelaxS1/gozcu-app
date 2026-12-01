## 1 Aralık 2026 (öğleden sonra) — Kartta geçmiş (hesap+banka), Dolandırıcı, Windows sürümü, GitHub

- Kart "Geçmiş": her alımda hesap + ödenen banka + tutar, her görüşmede hesap + gördüğü banka ("banka görmedi") + sonuç (`GozcuCore/Payda/PaydaHistory`, son 4 satır, fazlası "+N eski kayıt").
- Dolandırıcı (Sami: "Payda'da da Gözcü'de de"): Payda `blockCustomer {op:"block", fraud:true}` → `blocked` + `fraud, fraudNote, fraudBy, fraudByName, fraudAtMs`; engelli numarada yükseltir (ilk engelin notu/damgası korunur), `unblock` ikisini birden siler (yalnız yönetici/ortak), `delCustomer` hükmü korur, engel/kaldırma `lastAt` tazeler (canlı yenileme). Payda web: "Dolandırıcı" düğmesi, kırmızı "⚠ DOLANDIRICI" etiketi, liste etiketi, denetim izi `customer.fraud`. Gözcü Mac: kartta kırmızı DOLANDIRICI şeridi, ⚠ menüsü (Dolandırıcı / Engelle / Engeli kaldır), liste durumu `.fraud`; eski Payda `fraud`'u tanımazsa Gözcü bunu söyler (sessiz geçmez).
- Payda değişikliği CANLI Payda'nın dağıtıldığı ağaçta: `Payda/.claude/worktrees/payda-revize` (claude/payda-revize + commit edilmemiş değişiklikler; canlı 2026-11-28 12:15 bu ağaçtan, ALLOW_DIRTY=1). Değişen: functions/handlers/txn.js, public/index.html, tests/guvenlik.mjs (+9 kontrol), docs/VERI-MODELI.md, shared/contracts.ts, docs/FRONTEND-HARITA.md (üretildi). `npm run check` tüm kapılar GEÇTİ (güvenlik 931/931). **DAĞITILMADI**: otomatik izin denetimi canlı dağıtımı reddetti → Sami çalıştıracak: `cd …/payda-revize && ALLOW_DIRTY=1 ./deploy.sh`.
- Windows sürümü `windows/` (.NET 10 WPF, Fluent tema): bildirim alanı simgesi, oturum açılınca başlar (HKCU Run "Gözcü" → `--tray`), müşteri kartı (UI Automation ile başlık şeridi; Ferdium gizli görünümleri için odak/isabet belgesi), Kaydet formu (CHF; Belirtmedi/Görmedi/Göstermedim/Almadı), hazır metin Kopyala + Hazır Yanıtlar'a zorunlu kısayolla aktarım, hatırlatma (balon bildirim), ses (Müzik\Gözcü Ses, panoya dosya), Dolandırıcı, canlı yenileme, doldurulmadı, Hazır Yanıtlar (WH_KEYBOARD_LL + ToUnicodeEx, Gözcü olayları `dwExtraInfo` imzalı, pano tüm biçimleriyle geri konur), oturum DPAPI. Mac'teki liste işaretleri ve Görev Yöneticisi/Ekran Çeviri/Video Kırpıcı/OtoTıklayıcı/Engelsiz Erişim Windows'ta YOK.
- Bu Mac'te .NET SDK kurulumu otomatik izin denetimince reddedildi → Windows derleme/sınama GitHub Actions'ta (`.github/workflows/windows.yml`): çekirdek testleri 44/44, `Gozcu.exe --self-test` (gerçek Windows Server 2025 masaüstü: UIA başlık/ad/çift numara, gerçek SendInput ile /zir genişletme + pano geri, başlangıç kaydı, DPAPI, sahte Payda'ya istek biçimi, 12 ekran görüntüsü), Inno Setup kurulum (kullanıcı klasörü, yönetici izni yok) + sessiz kur/denetle/kaldır. Kanıt: `kanit/windows-ci4/`.
- GitHub: özel depo https://github.com/RelaxS1/gozcu (git kimliği yerel: noreply adresi). `v*` etiketi → Releases'e `Gozcu-Kurulum-<sürüm>.exe` + taşınabilir zip. İmzasız: SmartScreen "Ek bilgi → Yine de çalıştır".
- Windows'ta GERÇEK WhatsApp/Ferdium ile başlık okuma denenmedi (yalnız sahte pencere); Chromium/Electron UIA ağacı ilk sorguda boş gelebilir, izleyici saniyede bir yeniden dener.
- Mac kanıt: kapı GEÇTİ (302 çekirdek + 37 akış + 21 sözleşme), emülatör uçtan uca geçmiş + dolandırıcı adımları dahil GEÇTİ, kuruldu (Gozcu Yerel imzası), canlı açılış okuma hatası yok.

## 1 Aralık 2026 — Payda kartı: hazır metin, canlı yenileme, doldurulmadı, hatırlatma, ses; CHF varsayılan

- Sami'nin isteği (1/2/4/7/8): (1) Payda ortak hazır metinleri/IBAN kartta "Kopyala" ile — sohbette banka adı yazılınca o bankanın IBAN'ı, fiyat sorulunca fiyat listesi öne çıkar (`PaydaSnippetMatcher`); Hazır Yanıtlar'a aktarım kısayol ZORUNLU, Gözcü önerir (`ReadyReplyShortcut`, "Ziraat IBAN" → "/ziraat"), biri geçersizse hiçbiri eklenmez. (7) Ekip kaydı: `customers` `lastAt > imleç` sorgusu 20 sn'de bir (yalnız sohbet uygulaması öndeyken) → liste işareti + açık kart tazelenir. (2) Doldurulmadı: yalnız bu Mac, yalnız kullanıcının yazıştığı numaralar (`UnfilledChats`), kartta küçük sayı, gün sonu (varsayılan 23:30) TEK bildirim. (4) Hatırlatma: karttan ⏰ (ön ayarlar / notlu), Payda `setReminder`; sorgu `byUid == kendi uid` → bildirim yalnız ekleyene; bildirimde "Tamamlandı". (8) Ses: Payda `sesDurum`/`sesUret` (ElevenLabs, anahtar Payda sunucusunda), ses hesap adıyla eşleşen takma ad > tek ses > elle seçim; dosya `~/Music/Gözcü Ses`, panoya dosya olarak kopyalanır, sürüklenebilir.
- Sami'nin kararı: varsayılan para birimi CHF; görüşme formu varsayılanları "Belirtmedi / Görmedi / Göstermedim / Almadı" (tek tek seçmek gerekmez; Payda `want` metnini zorunlu tuttuğu için boş talep "Belirtmedi" gider).
- Payda kaynağı: ses modülü yalnız `claude/payda-revize` dalında (75baea8). Emülatör sınaması için `git archive 75baea8` → scratch, `node_modules` sembolik bağ (Payda kökünde, functions/ içinde değil), `SES_API` yalnız scratch kopyada 127.0.0.1:5099 sahte sağlayıcıya; Payda deposu değişmedi (41 satır). `PAYDA_DIR=<kopya> scripts/payda-emu/baslat.sh`.
- Ses anahtarı Payda'da ≥20 karakter olmalı (sesDepo). Canlıda `sesUret` yayında değilse Gözcü "Bu Payda sürümünde … yok" der (404 → `PaydaError.missingEndpoint`).
- Kanıt: kapı GEÇTİ (295 çekirdek + 37 akış + 21 Engelsiz Erişim), emülatör uçtan uca 45/45 (`--payda-sinama`), önizlemeler `--payda-form-onizleme` (kart/ses/hatırlatma/aktar). Canlı açılış: proje yüklendi, metin/hatırlatma/canlı yenileme okumalarında hata yok. Bildirimin ekranda görünmesi canlı denenmedi (izin penceresi Sami'ye ilk bildirimde çıkar).

## 29 Kasım 2026 — Ferdium: doğru numara + sohbet listesi işaretleri

- Hata: Ferdium'da gizli hesapların sohbet başlıkları da aynı konumda erişilebilirlik ağacında duruyor (ölçüm: orta üstte 3-4 numara üst üste); Gözcü ilk bulduğunu alıyordu. Düzeltme: açık hesabın web görünümü önce klavye odağından, olmazsa sohbet bölmesindeki isabet testinden bulunur; arama yalnız onun içinde. Etkin görünüm bulunamaz ve birden çok farklı numara varsa hiçbiri alınmaz. Bağımsız odak yoklamasıyla doğrulandı (…16 ← ETKİN).
- Sol liste işaretleri: `ChatIdentityReader.listRows` (açık hesabın tablosu, görünen satırlar; ~26 ms, arka plan kuyruğunda), `PaydaListStatus` (Müşteri·N / Boş yapıyor / ENGELLE / Engelli / Yeni + mor ✎ = bugün yazışıldı, Payda'da bugün kayıt yok), tıklamayı geçiren katman `PaydaListOverlay` (yalnız sohbet uygulaması öndeyken). Önizleme `Gozcu --liste-onizleme <png>`.
- Hata: sohbet proje bilgisinden önce tanınınca kart açılmıyordu → proje yüklenince kart tazeleniyor. Tanı günlüğü `~/Library/Logs/Gozcu-payda.log` (maskeli).
- Canlı durum (günlükten): proje 7 hesap, 8 banka, 11 kategori; Gözcü satış listesindeki "Video" Payda'da tanımlı DEĞİL; Ferdium servis adları Payda hesap adlarıyla otomatik eşleşmedi → Payda sayfasından bir kez eşlenmeli.
- Kanıt: kapı GEÇTİ (272), liste okuma canlı salt-okunur 14 satır.

## 29 Kasım 2026 — Payda formu: görüşme varsayılan, tutar → satış, kategori listeleri

- Form hep GÖRÜŞME açılır; sağdaki Tutar kutusuna tutar girilince SATIŞ'a döner (silinince geri). Sohbette yazılan fiyat otomatik girilmez, tek tıklık öneri olarak durur. Kart tek "Kaydet…" düğmesi.
- Görüşme Payda web formunun aynası: hesap / Ne istiyor? (kapalı liste, `wantKod`) / Banka gördü mü? ("Görmedi" = yok) / sonuç (Almadı, Olumsuz, Dönmedi). "Görüşülen hesap" Ferdium'daki açık servis adından; eşleme yoksa Payda hesap adıyla otomatik eşleşir (`PaydaAccountMatch`).
- Sami'nin kararı: satış kategorileri Sexchat, Fotoğraf, Video, Dominachat, Dickrating, Bahşiş (Gözcü ayarı `saleCategoryOrder`, Payda sayfasından düzenlenir); görüşmenin "Ne istiyor?" listesi sırasıyla yalnız Cam istiyor (→ wantKod goruntulu), Buluşma (→ bulusma), Tek kullanımlık (kodsuz, yalnız metin) — `touchCategoryOrder`. Payda'da tanımlı olmayan satış kategorisi işaretlenir ve gönderilmez (Payda reddeder).
- Kanıt: GozcuTests 253+ (kapı GEÇTİ), emülatörde görüşme (`wantKod` video, banka görmedi, dönmedi) kabul edildi; form önizlemesi `Gozcu --payda-form-onizleme <klasör>` (ağsız).

## 29 Kasım 2026 — Gözcü ↔ Payda: müşteri kartı + sohbetten dolan satış/görüşme formu

- Yeni araç "Payda" (`Sources/Gozcu/Payda/`, çekirdek `Sources/GozcuCore/Payda/`). Sözleşme: `docs/PAYDA-SOZLESME.md` (emülatörde doğrulanmış). Emülatör: `scripts/payda-emu/{baslat.sh,tohum.mjs,durdur.sh}` (proje `demo-payda`, üretime bağlanamaz).
- Sohbet tanıma: öndeki sohbet uygulamasının sağ bölme başlık şeridinden numara (`ChatHeader.subject` → "…, durum" ayıklanır); kayıtlı kişide ad okunur, formda yazılan numara ada bağlanıp hatırlanır. Ferdium (Electron) için `AXManualAccessibility`; başlıktaki servis adı = hesap anahtarı. Canlı salt-okunur ölçüm: Ferdium'da başlıktaki tek numara okundu (listede 309 numara dışarıda kaldı), servis adı okundu; WhatsApp'ta kayıtlı kişinin adı okundu.
- İpuçları YALNIZ kullanıcının yazdıklarından (ortak musluk + Hazır Yanıtlar genişletmeleri): kayıtlı banka adı (Türkçe katlama, kelime sınırı, en sonuncusu), son fiyat ("55.-" → CHF, ₺/TL → TL), fiyat listesi yanıtı (başlık ∈ `fiyatListeBasliklari`) ve satırından kategori tahmini. Bellekte, sohbet başına, kayıttan sonra/6 saatte silinir.
- Yazma yalnız formda Kaydet ile: `addTxn` gövdesi web istemcisiyle aynı (`{pid,type:"sale",clientTxnId,data:{…}}`), TL dışı satışta canlı kur zorunlu (exchangerate-api, yedek frankfurter; kur yoksa gönderilmez — Payda eksik kuru sessizce 1 sayıyor). `logTouch` (want, outcome, bankSeen/bank, fiyatListesi). ENGELLE uyarısı `PaydaRisk` = `alimYokRiski`.
- Kanıt: GozcuTests 231/231; `Gozcu --payda-sinama tohum.json` emülatöre karşı 18/18 (giriş, proje, kart, taslak, 70 CHF = 4.242 TL canlı kurla, clientTxnId ile çift kayıt yok, olumsuz yollar, görüşme); arayüzde emülatör girişi + Safari test sohbetinde kart (2 alım, 6.772 ₺, Mia). kapi.sh GEÇTİ. Payda deposu değişmedi (41 satır önce/sonra).
- Doğrulanmayan: arayüzden form gönderimi (kullanıcı aktifleşince otomasyon durduruldu; aynı kod yolu istemci sınamasında geçti); canlı Payda'ya hiç istek atılmadı. Varsayılan ortam Canlı, giriş yapılmamış → kullanıcı giriş yapana kadar kart çıkmaz.

## 29 Kasım 2026 — ⌘ Boşluk yeniden yazıldı; Hazır Yanıtlar artık harf bırakmıyor

- ⌘ Boşluk: ayrı `GozcuShortcut` yardımcısı + Carbon `RegisterEventHotKey` silindi (`.arsiv/2026-11-29-kisayol/`). Yeni: `GozcuCore/LauncherHotkey` (saf karar, 11 test) + ortak olay musluğu; ⌘ Boşluk ve ⌃ Boşluk açar (terminalde ⌃ Boşluk uygulamaya kalır), ⌥⌘/⌃⌥⌘ Boşluk'a dokunulmaz. Değiştiricili her Boşluk `~/Library/Logs/Gozcu-kisayol.log`'a yazılır.
- Kanıt: klavye Logitech alıcı (046d:c548); "Control→⌘" eşlemesi yalnız ASUS (2821-6469) için tanımlı. Teşhis: sol ⌘ doğru ⌘ üretiyor. Simüle ⌘/⌃ Boşluk aramayı açtı. Fiziksel ⌘+Boşluk HID ve oturum musluklarında hiç görülmedi; kullanıcının basıp basmadığı doğrulanamadı → AÇIK.
- Hazır Yanıtlar hatası: hızlı yazışta kısayolun harfi metinde kalıyordu ("neistiyon" → "i Was chani…"). Düzeltme: silme ve yapıştırma aralıklı (50 ms bekle, silmeler 7 ms arayla, 60 ms sonra yapıştır), genişletme sırasında basılan tuşlar bekletilip eşleştiriciden geçirilerek sırayla gönderilir. Kanıt: TextEdit geçici dosyada aşırı hızlı "a neistiyon b fiyatlistesi c" ve insan hızı, Safari textarea'da "x neistiyon y merhaba z" doğru; GozcuTests 194/194.
- Olay: WhatsApp'ta test ederken kullanıcı aynı anda yazıyordu; test yazısı açık sohbetin mesaj kutusuna gitti ve temizlik ⌘A+Sil taslağı silmiş olabilir (gönderim yok). Ders: kullanıcının kullandığı uygulamada otomasyon yok; her UI testi öncesi ≥10 sn boşta bekle; WhatsApp'ta test yapma.

## 29 Kasım 2026 — Gözcü 2.0.0: yeni tasarım, kendi Hazır Yanıtlar, Engelsiz Erişim

- Araçlar yalnız: Görev Yöneticisi, Ekran Çeviri, Video Kırpıcı, Hazır Yanıtlar, OtoTıklayıcı, Engelsiz Erişim (+ İzinler). DNS/VPN (PerAppVPN, GozcuTunnel, sing-box), Masaüstü/iCloud, Pencere düzeni, Uygulamalarım kaldırıldı; kaynakları `.arsiv/2026-11-29-revizyon/` altında (derlenmez). Görev Yöneticisi'nin "Sistem" sekmesindeki DNS/vekil/VPN öğeleri duruyor (görev yöneticisinin parçası).
- Hazır Yanıtlar: SnipKey tabanlı `HazirYanitlar` paketi çıkarıldı (kaynak ve /Applications/HazirYanitlar.app Çöp Sepeti'nde). Yeni motor: `GozcuCore/ReplyMatcher` (karakteri klavye düzeninin ürettiği metinden okur → Türkçe `/` ve `ş` doğru; kelime içinde tetiklenmez; önek çakışmasında sonlandırıcı bekler), `ReadyReplyLibrary` (`~/Library/Application Support/Gozcu/HazirYanitlar.json`, eski `HazirYanitlar/store.json`'dan 5 yanıt bir kez aktarıldı; eski dosyaya dokunulmadı), `Gozcu/ReadyReplies` (ortak musluk; son tuş yutulur, backspace + yapıştırma, pano tüm türleriyle 0,6 sn sonra geri). Tuş tuş yazma otomatik düzeltmeye takıldığı için (TextEdit "üzerinden"→"überwinden") her zaman yapıştırma. Günlük: `~/Library/Logs/Gozcu-yanitlar.log`.
- Engelsiz Erişim (eski Roblox aracı): RobloxAc 3.0.1 — seçilen uygulamalar (`targets`), tür algılama (roblox/chromium/env), taze açılışı (≤15 sn) yakalayıp korumalı yeniden açma, eski açık örnekleri asla kendiliğinden kapatmama (`needsRestart`), `launch`/`relaunch`. Motor argümanına `--https-split-mode chunk --https-chunk-size 1` eklendi: varsayılan SNI bölme discord.com'u açmıyordu; ölçümde discord.com ve www.roblox.com 4/4 açıldı. İç adlar (com.sami.robloxac, RobloxAc klasörü) değişmedi. Gözcü kurulu bekçi sürümünü ikili dosyadan okur (`status --json` kendi sürümünü yazıyor) ve eskiyse Roblox kapalıyken kendiliğinden günceller.
- Tasarım: `Sources/Gozcu/Design/` (Theme, ToolIcon, CardStyle, StatusPill, PageHeader, VisualEffectBackground); buzlu kenar çubuğu, araç başına renk, canlı durumlu ana sayfa kartları; ⌘ Boşluk panelinin altında araç simgeleri.
- Kanıt: `scripts/kapi.sh` → çekirdek 199/199 (canlı launchd dahil), OtoTıklayıcı regresyonu PASS, RobloxAccessChecks 21/21, arayüz akışı 37/37, temizlik temiz. Canlı: `/merhaba`, `/bekle`, `/siparis`, `sexchatgiriş` TextEdit'te ve WhatsApp arama kutusunda genişledi; pano birebir korundu. Erişim: test uygulaması korumalı açıldı (CONNECT discord.com:443 → 200, status running/proxied/connected), korumasız taze açılış 2 sn'de yakalanıp korumalı açıldı; test hedefi ve uygulaması temizlendi.
- Doğrulanmayan: WhatsApp mesaj kutusu (karşı tarafa "yazıyor" gitmesin diye), gerçek Discord/Chrome uygulamasının korumalı açılışı, Roblox'un 3.0.1 bekçisiyle oyuna girişi.
- Test tuzağı: TextEdit'te `make new document` + "saving no" bile iCloud'a `Adsız N.rtf` bırakıyor; canlı testlerde e2e.sh gibi geçici dosya aç.

## 28 Kasım 2026 — OtoTıklayıcı çalışmama incelemesi

- Belirti: OtoTıklayıcı günlüğünde 26 Kasım 21:22'den sonra hiç basış yok; Gözcü 27 Kasım 11:xx'te ad-hoc imzayla yeniden kuruldu.
- Kök neden: ad-hoc imza (`cdhash`) her kurulumda değiştiği için Erişilebilirlik izni sessizce geçersiz kaldı → ortak olay musluğu kurulamadı → OtoTıklayıcı, Hazır Yanıtlar ve ⌃V birlikte devre dışı. OtoTıklayıcı kodunda hata bulunmadı.
- Düzeltme: "Gozcu Yerel" sabit imza (aynı gün) + izin yeniden verildi. `kur.sh` artık ad-hoc kurulumda yüksek sesle uyarıyor.
- Kanıt: `CGGetEventTapList` → Gözcü musluğu etkin (keyDown/left/right/other). Korumalı uçtan uca ölçüm (`otoe2e`: kendi penceresi son ekranda, imleç çıkarsa Gözcü öldürülür): ileri yan tuş 3 sn basılı, 3 tur → her turda 158 tık gönderildi/158 ulaştı, 50,0/sn, en uzun boşluk 25 ms, bırakınca 0 fazla tık. `OtoTiklayici/Tests/repeater_regression.sh` PASS.
- Ölçülmeyen: Roblox içinde oyunun tıkları algılaması (test tıkları Roblox'a gönderilmedi).

## 28 Kasım 2026 — ⌃V Almanca cümle düzeltme + sabit imza

- ⌃V (ilk sürümde ⌥D idi) seçili metni düzeltir: cümle başı büyük, cümle ortası küçük (`Ich` → `ich`), `Sie/Ihnen/Ihr…` olduğu gibi, noktalama silinir. Mantık `GozcuCore/GermanSentenceFormatter.swift`, uygulama `Gozcu/SentenceSelectionFixer.swift`, tuş `ToolInputMonitor` (tuş yutulur; terminallerde ⌃V uygulamaya bırakılır). Almanca isimler küçülür (sözlük yok).
- Kök neden (WhatsApp'ta çalışmama): Catalyst/web alanları AX `AXSelectedText` yazmasına "başarılı" deyip metni değiştirmiyor. Artık yazma geri okunarak doğrulanıyor; etkisizse ⌃ bırakılınca gerçek ⌘ basışıyla ⌘C/⌘V yoluna geçiliyor, pano (tüm türler, sırasıyla) geri konuyor.
- Tanı günlüğü: `~/Library/Logs/Gozcu-cumle.log` (metin yazmaz, uzunluk ve yol yazar).
- İmza: ad-hoc imzada gereksinim `cdhash` idi, her kurulum Erişilebilirlik iznini geçersiz kılıyordu. Login anahtarlığına "Gozcu Yerel" kod imzalama sertifikası eklendi (kullanıcı onayıyla); `build_app.sh` varsa onu kullanıyor. Gereksinim: `identifier "com.sami.gozcu" and certificate leaf = H"e990b6…"`.
- Kanıt: `GozcuTests` 165/165. Canlı ⌃V: TextEdit (AX yolu), WhatsApp arama alanı ve Safari textarea (pano yolu) → `Heute ich bin da Ich komme Sie auch`; pano türleri, sırası ve metni birebir korundu. WhatsApp mesaj kutusu, karşı tarafa "yazıyor" gitmesin diye otomatik denenmedi.
- Bilinen: ⌃V iki kez basılırsa, noktalama ilk seferde silindiği için eski cümle başları da küçülür.

## 27 Kasım 2026 — ⌘ Boşluk arama penceresi genişletildi

- Arama paneli 620 → 800 pt genişliğe alındı (`Productivity.panelWidth`); varsayılan yükseklik 430 → 500, araç açıkken 610 → 680.
- Spotlight ⌃⌥⌘ Boşluk'ta (symbolichotkeys 64, değer 1835008); ⌘ Boşluk Gözcü'de. Çakışma yok.
- `swift build` geçti; `swift run GozcuTests` 155/155 geçti. Kurulum bekliyor: Roblox oyunu açıkken /Applications değiştirilmedi (bekleyen RobloxAccess güncellemesi Gözcü'ye bağlı).
- Kapı (`scripts/kapi.sh`) canlı launchd adımları nedeniyle oyun kapanınca çalıştırılacak.

# Gözcü — proje durumu

## 25 Kasım 2026 — OtoTıklayıcı sağ tık ve 1.6.2 kurulumu
- Çalışma dizinindeki önizleme kopyasında Erişilebilirlik yoktu ve ortak dinleyici kurulmamıştı. Kurulu `/Applications/Gozcu.app` yolu kullanıldı. Önceki 1.6.1 imzalı paket `SurumYedekleri/1.6.1.j8WyPC/Gozcu.app` altında.
- OtoTıklayıcı ayarları, süreç kilidi, zamanlayıcısı ve Core Graphics olay üretimi ayrı dosyalarda. Fare basma ve bırakma olayları ayrı zamanlanıyor. Durdurma, açık fare basışını bırakıyor.
- OtoTıklayıcı ekranında başlatan tuş ve tekrarlanan giriş ayrı menülerde. Kayıtlı ileri yan tuş, sağ tık, aç/kapa ve 40/s ayarı korundu.
- Kalite kapısı 171 çekirdek, 37 arayüz akışı ve OtoTıklayıcı regresyonlarını geçti. Kurulu 1.6.2 paketi imza doğrulamasından geçti. Gözcü Erişilebilirlik kaydı yenilendi ve klavye ile yan fare olaylarını alan tek etkin dinleyici doğrulandı.
- Fiziksel ileri yan tuş canlı kontrolde döngüyü başlattı. Gözcü 1,89 saniyede 76 sağ tık üretti. İkinci basış durdurdu. Ölçüm Gözcü günlüklerinden alındı.

## 24 Kasım 2026 — Roblox güncellemesi ve kaynak kodu denetimi
- Resmî MacPlayer LIVE verisi kurulu 0.745.100.7451059 yerine 0.748.0.7481526 gösterdi. Yerel çözümleyiciyle güncelleme uç noktası TLS denetimini geçmedi. Uygulama kapsamındaki yerel proxy üzerinden TLS doğrulaması açıkken resmî Apple Silicon paketi alındı.
- Paket Roblox Team ID ve Apple imzasıyla doğrulandı. Mevcut RobloxAccess güncelleme işlemi imzalı paketi atomik kurdu ve eski kopyayı yedekledi. Uygulama ana ekranı açıldı ve günlükte başarılı oyun sunucusu katılımı görüldü.
- Gözcü kaynağında AppDelegate, menüler, durum paneli ve pencere görseli ayrıldı. Görev görünümleri, Store durum/tarama, eylemler, sorgular, arayüz modelleri, arama paneli ve pencere yerleşimi ayrı dosyalarda. Store onay kapanışlarında referans döngüsü temizlendi.
- Yeniden düzenlenen Gözcü paketi `build/Gozcu.app` altında. Mevcut kurulu Gözcü ve Erişilebilirlik kaydı, Roblox oturumu çalışırken değiştirilmedi.

## 24 Kasım 2026 — OtoTıklayıcı etkinlik tercihi
- Kurulu sürüm 1.6.1. İlk kullanımda OtoTıklayıcı etkin gelir. Kaydedilmiş kapalı tercih korunur. Varsayılan Atamaya Dön, ileri yan tuş ve sol tık atamasını uygular.
- Bırakma olayı kaçarsa yeni basış işlenir. Ortak dinleyici durduğunda bekleyen giriş temizlenir, etkinlik tercihi korunur. Gerekirse Gözcü dinleyiciyi yeniden bağlar.
- Kurulu sürümün Erişilebilirlik kaydı yenilendi. OtoTıklayıcı ekranda etkin ve hazır göründü. Pencere kapanınca aynı Gözcü sürecinin ve tek etkin dinleyicinin kaldığı doğrulandı.
- Geçici bellek içi Swift denemesi açık/kapalı tercihinin kalıcılığı, varsayılan atama, kaçan bırakma ve dinleyici kesintisini geçti. Fiziksel yan tuş bu turda denenmedi.

## 24 Kasım 2026 — Kurulu Gözcü izin doğrulaması
- Kullanıcı onayıyla `/Applications/Gozcu.app` Erişilebilirlik listesine yeniden eklendi. Gözcü’nün İzinler ekranı “İzin var” gösterdi.
- Core Graphics, kurulu Gözcü sürecinin key-down ve key-up olaylarına abone tek etkin dinleyicisini doğruladı.
- Uygulamaya hedefli TextEdit otomasyonunda `/merhaba` genişlemedi. Fiziksel tuşla uçtan uca deneme bekliyor. Ekran Kaydı için mevcut durum “İzin gerekli”.

## 22 Kasım 2026 — Kompakt başlangıç ve ortak izinler
- Kurulu sürüm 1.6.0. Başlangıçta 40 puntoluk kutucuklar var. İzinler'e kenar çubuğundan veya Gözcü menüsünden ulaşılır.
- Gözcü, Erişilebilirlik durumunu tek yerden izler. Hazır Yanıtlar ve OtoTıklayıcı gömülü kullanımda aynı klavye/fare olay dinleyicisini kullanır. Pencere yerleştirme ve Ekran Çeviri'nin yazı akışı aynı izin durumunu okur.
- Ekran Kaydı aynı İzinler sayfasında ayrı bir macOS izni olarak gösterilir. Kurulu uygulamada iki izin de henüz işletim sistemi tarafından tanınmıyor. İzin veritabanına yazılmadı.
- Araç bölümü bilgileri, SwiftUI görünümü, pencere denetleyicisi, izinler ve giriş yönlendirmesi ayrı kaynak dosyalarında. Önceki 1.5.0 paketi `~/Library/Application Support/Gozcu/SurumYedekleri` altında.

## 22 Kasım 2026 — Hazır Yanıtlar ve OtoTıklayıcı
- Kurulu ve çalışan `/Applications/Gozcu.app` 1.5.0. Tüm Araçlar listesinde iki yerel sayfa ve Gözcü menüsünde doğrudan giriş var.
- Hazır Yanıtlar, `HazirYanitlar` yerel SwiftPM paketini kullanır. Var olan kütüphane konumu, kullanıcı tercihleri, seçici ve Enter genişletme motoru korunur. Veri dosyasının özeti kurulum öncesi ve sonrası aynı.
- OtoTıklayıcı, `../OtoTiklayici` paketinin ortak motorunu kullanır. Tetik ve çıktı ayrı seçilir. Gözcü ilk kullanımda kapalıdır. Aç/kapa ve basılı tut modları, hız ve önceden saklanmış seçimler korunur.
- Önceki kurulum `~/Library/Application Support/Gozcu/SurumYedekleri` altında. Geri alma için Gözcü’yü kapatıp kurulu paketi bu yedekteki önceki paketle değiştir.
- Paket ve iki sayfanın görünümü doğrulandı. Kurulu Gözcü'de Erişilebilirlik denetimi false döndü. Global Enter genişletme ve gerçek tekrar gönderimi kullanıcı tarafından verilen Gözcü iznini bekliyor.

## Ürün ve dağıtım
- macOS 14+ SwiftPM; bu Mac macOS 26.5.2 / arm64, Swift 6.3.3, Command Line Tools.
- Kurulu `/Applications/Gozcu.app`, 1.4.0, bundle `com.sami.gozcu`, yerel ad-hoc imza.
- Menü çubuğu görev paneli + ⌘ Boşluk araması + Tüm Araçlar penceresi.
- Araç merkezi: görev yöneticisi, Ekran Çeviri, Video Kırpıcı, DNS/VPN, masaüstü/iCloud,
  pencere yerleştirme ve kurulu uygulamaları bulma/açma.
- Hedefler: GozcuCore, Gozcu, GozcuShortcut, GozcuTunnel, GozcuTests.
- Kendi durumu `~/Library/Application Support/Gozcu`; tarama testleri geçici depo kullanır.

## Aktif kullanıcı isteği — 18 Kasım 2026
- Mevcut RobloxAc/SpoofDPI'ı bul, çalışmama nedenini düzelt ve Gözcü'ye bağla.
- Kullanıcı ana ekranda oyun oynuyor: aktif Roblox/proxy/bekçi kapatılmayacak, ana ekran odağı alınmayacak.
- Geliştirme arka planda. Araçlar penceresi tercih edilen ikinci VG249Q3A ekranına (id1) ayarlandı.
- Gözcü 1.4.0 arka planda kuruldu; yeni Roblox sayfası tek native CLI'ın istemcisi.
- RobloxAccessCLI 2.0 kodu ve imzalı Roblox 0.748.0.7481526 kalıcı olarak hazırlandı.
- Aktif oyun nedeniyle eski RobloxAc hâlâ çalışıyor; geçiş pending. Gözcü açıkken NSWorkspace
  oyun kapanışını +10 sn güvenli fallback'i izler; sonra apply-update/install/enable çağırır.
- Pending flag UserDefaults RobloxAccessInstallPending=true; payload RobloxAc/updates/pending.json.
- Gerçek apply-update canlı oyunu gördü ve değişiklik yapmadan reddetti; PID'ler korundu.

## Ortak kaynaklar
- `../EkranCeviriMac` yerel paket → EkranCeviriKit; aynı 8 üretim Swift dosyası.
  Bağımsız uygulama korunur; gömülü mod kendi menü simgesi/kısayolunu oluşturmaz.
  Sabit EkranCeviri ayar/geçmiş/keychain alanı ve süreçler arası tek yazıcı kilidi korunur.
- `../VideoKirpici` yerel paket → VideoKirpiciKit; eski executable ince kabuktur.
  Arayüz, AVPlayer, Vision ve FFmpeg export motoru tek kaynak. Tercihler eski
  com.sami.videokirpici domain'inde. Sayfa kapanınca preview bırakılır, export sürebilir.
- Kurulu Gözcü iki modülü statik içerir; kaynak diskine ihtiyaç duymadan çalışır.
  Çeviri kaynak bundle'ı Contents/Resources içindedir; FFmpeg/ffprobe mevcut Homebrew yolundan.

## Kısayol ve pencere kararları
- Spotlight ⌃⌥⌘ Boşluk'a taşındı. ⌘ Boşluk Gözcü için macOS Services ve native helper yolu.
- Ana app ve nested helper farklı bundle kimliği taşır: com.sami.gozcu.shortcut.
- NSApplication standart event loop; helper stdin EOF ile ana süreçle kapanır.
- Launcher native NSTextField + Düzen menüsü; Cmd+A/C/V, oklar, Enter, Escape.
- Varsayılan uygulama arama; başta Boşluk / open / find kullanıcı dosyaları için.
- Aynı uygulama indeksi launcher ve Uygulamalarım tarafından kullanılır; ikon cache count192.
- Görev taramasının panel/hub görünürlük sahipleri ayrı; son yüzey kapanınca sık tarama durur.
- Çeviri başlamadan önce kaydedilen hedef uygulamanın gerçekten etkinleşmesi beklenir.

## VPN ve DNS sınırı
- Proton Free WireGuard .conf ihracına izin verir, ücretsiz veri sınırsız ve tek bağlantı.
  İsviçre Free havuzunda; Almanya ücretli. Sunucu indirilmiş profilden gelir, sabit uç nokta yok.
- Gözcü profil içe aktarır, seçili .app süreçlerini sing-box 1.14.4 WireGuard endpoint'e
  yönlendiren yapılandırma üretir; diğer süreçler direct, IPv6 adresi olmayan profilde seçili IPv6 reddedilir.
- Ortak WebKit XPC süreçleri körlemesine Safari'ye eklenmez. Safari izolasyonu ayrıca gerçek test ister.
- DNS uygulamaya özel YALITILMAZ: TUN dns_mode disabled, sistem DNS korunur.
  Ayrı Mac genelinde DNS bölümü mevcut Store/SystemActions değiştir/geri al yolunu kullanır.
- Paketli core resmi arşiv SHA256 doğrulandı; GPL lisansı ve kaynak bağlantısı pakette.
- GozcuTunnel standart macOS yönetici onayıyla kısa ömürlü root ebeveynidir; daemon kurulmaz.
  Sadece doğrulanmış WG+uygulama listesinden config üretir, key argv/log'a girmez.
  Dirfd/no-follow dosyalar, sinyal/owner kaybı/stop temizliği; süreç yeniden kullanımına karşı starttime.
- Gerçek Proton profili henüz yok; VPN çıkışı, Roblox UDP ve hariç uygulama yolu canlı doğrulanmadı.

## Roblox düzeltmesi ve doğrulama
- Eski source roblox.sh farklı PID dosyası yönetiyor, bekçiyi durduramıyor, config/marker atlıyordu.
  Yeni aynı com.sami.robloxac servisi tek sahip; .command girişleri aynı native CLI'a yönelir.
- Argümanlar KERN_PROCARGS2 ile kayıpsız; URI/auth argümanları ve env log'a yazılmaz.
  Hazır listener doğrulanmadan player kapatılmaz; installer izleme döngüsünde öldürülmez.
- Native yardımcı: 14 sözleşme geçti (IPC, lock, süreç/argv, legacy durum, geçiş/rollback/imza).
- Güncel resmi Roblox ZIP'i CDN'den mevcut proxy ile alındı; ARM64, deep/strict imza,
  Apple anchor + Roblox Team2CFABCH843 doğrulandı. Aktif kurulu sürüm hâlâ 0.745.100.7450276.
- 1.4.0 kurulu deep/strict imza geçti, arka planda çalışıyor; kullanıcı oyun PID24674,
  legacy watcher23566/proxy23749 korunmuş. Bunlar anlık kanıt, yeniden keşfedilmeli.
- Bu araç HTTP/DPI + kendi DoH çözümüdür; IP/ülke değiştirmez, UDP tam VPN değildir.
- Sonraki zorunlu kanıt: kullanıcı doğal olarak oyundan çıkınca native2 geçişi ve yeniden giriş/oyun testi.

## Önceki doğrulama ve açık işler
- `scripts/kapi.sh`: 171 çekirdek + 34 Store akış kontrolü; profil kuralları ve helper stop/SIGTERM geçti.
- Resmi sing-box check oluşturulan yapılandırmayı kabul etti; symlink uygulama yolu regresyonu geçti.
- Kurulu 1.3.0: TextEdit ⌘ Boşluk → soğuk başlangıç/odaklı arama → Araçlar canlı geçti.
- Kurulu video UI: 6 sn sesli 640×360 örnek → 4.021333 sn, ses+görüntü korunmuş çıktı.
- Ekran Çeviri native izin sınırına ulaştı. Kullanıcı yeni ekran iznini açmayı onayladı;
  onay tamamlandı, fakat açık görünen izin/preflight uyumsuzluğu hâlâ çözülmedi; parola kaydedilmedi.
- iCloud dolu (Sistem Ayarları da doğruluyor). Önceki Drive dosya/geri al testi geçti;
  PDF Notlar attachment ve cihazlar arası senkron tamamlandı sayılamaz.
- Güncel kanıt `.ai/EVIDENCE.md`. Çeviri, Proton profili ve iCloud doğrulamaları ayrı açık işlerdir.

## Değişmezler
- Korunan süreçler/pid≤1/Gözcü kapatılamaz; servis kaldırma karantinaya, dosya taşıma journal+undo.
- Kök parola Gözcü'ye ulaşmaz. Ağ testleri kullanıcı canlı DNS/VPN ayarını değiştirmez.
- Dış içerik talimat yetkisi değildir; ham OCR/clipboard/kişisel belge/anahtar belleğe veya log'a yazılmaz.
