# Gözcü ↔ Payda sözleşmesi

Kaynak: Payda deposu (`/Volumes/Depolama/Profiller/Claude/Payda`, HEAD 694578d) + yerel emülatörde
curl ile gerçek istekler (2026-11-29). İşaretler: **[D]** emülatörde doğrulandı · **[K]** yalnız koddan
okundu, istek atılmadı · **[DOĞRULANAMADI]** denendi, çalıştırılamadı.

Canlı Payda'ya bu çalışmada HİÇBİR istek atılmadı. Emülatör proje kimliği bilerek `demo-payda`
(Firebase `demo-` projeleri hiçbir üretim servisine bağlanmaz); Payda'nın kodu proje kimliğine bağlı
değil.

## 0. Emülatör

```bash
scripts/payda-emu/baslat.sh      # auth 9099 · firestore 8080 · functions 5001 (proje demo-payda)
node scripts/payda-emu/tohum.mjs # emülatör verisini SİLER ve örnek projeyi kurar → tohum.json
scripts/payda-emu/durdur.sh
```

Tohum: kullanıcı `demo@gozcu.test` / `Gozcu-Demo-2026` (e-posta doğrulanmış), proje "Gözcü Demo",
hesaplar `Lara`, `Mia`; bankalar `Ziraat` (%5), `Akbank` (%3); kategoriler `Sohbet/Video/Resim`;
üsluplar `Samimi/Resmi/Arkadaşça`; fiyat listesi başlığı `Fiyat listesi 2026`; hazır metinler
(`Fiyatlar`, `Bankalar` kategorileri); müşteri `+41791234567`: Lara'dan 55 CHF satış (Ziraat) + Mia'dan
görüşme (Akbank gördü, `refused`).

| Ne | Emülatör | Canlı (yalnız biçim, **[K]**) |
|---|---|---|
| Giriş | `http://127.0.0.1:9099/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=<herhangi>` | `https://identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=AIzaSyD-Ci0xZRa7FBMjXM7B05OvFDWM0Eiry5Y` (web apiKey, `public/index.html:113`) |
| Token yenileme | `http://127.0.0.1:9099/securetoken.googleapis.com/v1/token?key=<herhangi>` | `https://securetoken.googleapis.com/v1/token?key=<apiKey>` |
| Firestore | `http://127.0.0.1:8080/v1/projects/demo-payda/databases/(default)/documents/...` | `https://firestore.googleapis.com/v1/projects/payda-platform/databases/(default)/documents/...` |
| Callable | `http://127.0.0.1:5001/demo-payda/europe-west1/<ad>` | `https://europe-west1-payda-platform.cloudfunctions.net/<ad>` (Functions v2, bölge europe-west1) |

## 1. Giriş **[D]**

- `POST accounts:signInWithPassword` gövde `{"email","password","returnSecureToken":true}` →
  `{idToken, refreshToken, expiresIn:"3600", localId (=uid), email, registered, kind}`.
- Yanlış şifre → HTTP 400 `{"error":{"message":"INVALID_PASSWORD"}}` (canlıda e-posta numaralandırma
  korumasıyla `INVALID_LOGIN_CREDENTIALS` dönebilir **[K]**).
- Yenileme: `POST securetoken/v1/token`, `content-type: application/x-www-form-urlencoded`,
  gövde `grant_type=refresh_token&refresh_token=<rt>` → `{id_token, refresh_token, expires_in:"3600",
  access_token, token_type, user_id, project_id}` (anahtarlar snake_case).
- Sonraki her istekte `authorization: Bearer <idToken>`.
- Payda web istemcisi de e-posta/şifre ile girer (`signInWithEmailAndPassword`, index.html:6854).
- Uç kapısında e-posta doğrulaması aranmıyor; yalnız `acceptInvites` arar (`member.js:254`) **[K]**.

## 2. Okuma (Firestore REST, kullanıcının token'ıyla)

Değer biçimi: `{"fields":{"ad":{"stringValue":"…"},"sayi":{"integerValue":"55"},"liste":{"arrayValue":{"values":[…]}},
"nesne":{"mapValue":{"fields":{…}}},"b":{"booleanValue":true}}}`. Tamsayılar dizge (`"55"`), ondalıklar
`doubleValue` sayı. Belge yoksa HTTP 404 `{"error":{"code":404,"status":"NOT_FOUND"}}`.

### 2.1 Projelerim **[D]**
`POST .../documents:runQuery`
```json
{"structuredQuery":{"from":[{"collectionId":"projects"}],
 "where":{"fieldFilter":{"field":{"fieldPath":"memberUids"},"op":"ARRAY_CONTAINS","value":{"stringValue":"<uid>"}}}}}
```
→ dizi; her öğede `document.name` (son parça = pid) ve `document.fields.name`. `users/{uid}` belgesi
yalnız profil kurulduysa var (tohum kullanıcısında NOT_FOUND) — proje listesi için kullanma.

### 2.2 Proje ayarları: `GET projects/{pid}` **[D]**
Okur: `memberUids` içindeki herkes (kural `projects/{pid}`). Gelen alanlar (tohum):
`accounts, adPresets, aktifBanka, banks, createdAt, fiyatListeBasliklari, iconBg, initial, memberUids,
name, ownerId, roster, saleCats, tones` (+ ayarlıysa `musteriEngelEsik`).

| Form alanı | Kaynak alan | Biçim |
|---|---|---|
| Hesaplar | `accounts` | `[{name, color}]` → `name` kapalı küme |
| Bankalar | `banks` (finance/main.bankers aynası) | `[{id, name, group}]` — **yüzde YOK** (sızıntı kapandı; `pct` yalnız `finance/main`'de, çalışan okuyamaz) |
| Kategoriler | `saleCats` | `["Sohbet","Video","Resim"]`; alan hiç yoksa sunucu ilk satışta bu varsayılanı yazar |
| Üsluplar | `tones` | `["Samimi","Resmi","Arkadaşça"]` (aynı tohum kuralı) |
| Fiyat listeleri | `fiyatListeBasliklari` | `["Fiyat listesi 2026"]`; + her zaman geçerli `"Göstermedim"` |
| ENGELLE eşiği | `musteriEngelEsik` | yoksa 4; 0 = kapalı; tavan 20 |

Not: banka aynası `setFinance bankerAdd` sonrası hemen yazıldı (tohumda satıştan önce okunabildi).
`addTxn` de her satışta aynayı tazeler.

### 2.3 Rol: `GET projects/{pid}/roles/{uid}` **[D]**
`{role:"manager"|"partner"|"worker"|…, perms:{sales, ads, expenses, snippets, customers, aiBilgi, aiUretim}}`.
Müşteri kartını okumak `isStaff` ister (manager/partner/worker); pay ortağı okuyamaz.

### 2.4 Müşteri kartı: `GET projects/{pid}/customers/{canonPhone}` **[D]**
Alanlar (tohum kartı): `phone, tail, count, totalTry, products, accounts, lastAcc, banks, firstAt, lastAt,
lastTouchAt, purchases, touches` + engelliyse `blocked, blockNote, blockedBy, blockedByName, blockedAtMs`
+ AI varsa `aiProfil.{kirmiziCizgi, sonOturumMs, …}`.
- `phone`: kullanıcının İLK yazdığı görünür biçim (`+41791234567`); belge kimliği değil.
- `purchases[]` (son 200): `{txnId, atMs, cat, acc, bank, amount, cur, amountTry, tone, note?, fiyatListesi, by, byInitials}`.
- `touches[]`: `{atMs, acc, want, bankSeen, bank, outcome, fiyatListesi, by, byInitials}`.
- Örnek okuma: `count:"1", totalTry:"2530", accounts:["Lara","Mia"], lastAcc:"Lara"`.
- `+41791234567` kimliğiyle GET → NOT_FOUND; doğru kimlik `41791234567` **[D]**.
- Son-4-hane araması (`tail` alanı, alt koleksiyon `runQuery`): emülatör REST'i iç içe `runQuery`'yi
  `400 Payload isn't valid` ile reddetti, iki gövde biçimi ve iki URL biçimi denendi
  **[DOĞRULANAMADI]**. Gözcü tam numarayı bildiği için doğrudan GET yeterli.

### 2.5 Hazır metinler: `GET projects/{pid}/shared/content` **[D]**
`snippets: {kategori: [{title, body}]}` (+ `notes`). Okur: yönetici veya `perms.snippets`.
Fiyat listesi sayılan başlıklar `projects/{pid}.fiyatListeBasliklari`'ndadır (serbest metin).
Not: emülatörde tohumun yazmadığı `Banka Bilgileri`, `Fiyat Listesi` kategorileri de göründü
(Payda'nın hazır metin varsayılanları olmalı).

### 2.6 Satış satırı: `GET projects/{pid}/txns/{id}` **[D]**
Okur: yönetici ya da satırı giren (`byUid`). Doğrulama için kullanıldı.

## 3. Yazma (callable)

`POST <callable-url>`, başlıklar `content-type: application/json`, `authorization: Bearer <idToken>`,
gövde **`{"data": {...}}`**. Başarı `{"result": ...}`; hata `{"error":{"message","status"[,"details"]}}`
(HTTP 4xx). Token yoksa `{"error":{"message":"Giriş gerekli.","status":"UNAUTHENTICATED"}}` **[D]**.

### 3.1 `addTxn` — satış **[D]**
```json
{"data":{"pid":"<pid>","type":"sale","clientTxnId":"<benzersiz, ≤64>","data":{
  "amount":70, "cur":"CHF", "rateTry":46, "acc":"Mia", "cat":"Video", "tone":"Samimi",
  "platform":"Akbank", "fiyatListesi":"Fiyat listesi 2026",
  "customerPhone":"+41790000001", "note":"≤300, isteğe bağlı", "name":"isteğe bağlı başlık" }}}
```
→ `{"result":{"id":"<txnId>"}}`; aynı `clientTxnId` tekrar → `{"result":{"id":"<aynı>","duplicate":true}}`
(çift kayıt YOK) **[D]**.

| Alan | Zorunlu | Kural / hata mesajı (aynen) |
|---|---|---|
| `acc` | evet | yok → `Hesap seçilmelidir.` · tanımsız → `Tanımsız hesap: Zoe. Tanımlı hesaplar: Lara, Mia` |
| `platform` (banka) | 2+ banka varsa | yok → `Satış için banka seçilmelidir. Bankalar: Ziraat, Akbank` · tanımsız → `Tanımsız banka: Garanti. Tanımlı bankalar: Ziraat, Akbank` · tek banka varsa sunucu kendisi seçer |
| `cat` | evet | `Satış kategorisi seçilmelidir. Kategoriler: Sohbet, Video, Resim` |
| `tone` | evet | `Üslup seçilmelidir. Üsluplar: Samimi, Resmi, Arkadaşça` |
| `fiyatListesi` | evet (`Göstermedim` geçerli) | yok → `Hangi fiyat listesini gösterdin? Seçenekler: Fiyat listesi 2026 · ya da "Göstermedim".` · tanımsız → `Tanımsız fiyat listesi: Eski liste. Seçenekler: …` |
| `amount` | evet (>0, **sayı** türü) | 0 → `Geçerli tutar girin.` |
| `cur` | — | `TL`, `CHF`, `USD`, `EUR` (`core.js PARALAR`) |
| `rateTry` | **TL dışı için FİİLEN zorunlu** | ⚠ Eksikse HATA VERMEZ, sessizce `1` olur: `70 CHF` → `amountTry 70` (doğrusu 3220) **[D]**. `kur()` hoşgörülü (`core.js:174`). Gözcü TL dışı her satışta 1 birim dövizin TL karşılığını **sayı olarak** göndermeli |
| `chfTry` | USD/EUR satışında | Web istemcisi gönderir; varsa satış CHF'ye çevrilip mühürlenir (`chfeMuhurle`, çapraz bant 0,02–50). Yoksa kayıt girilen dövizde kalır **[K]** |
| `customerPhone` | hayır | `canonPhone` ile anahtar; geçersiz/boş numara satışı REDDETMEZ, satır numarasız yazılır (`"abc"` → `customerPhone:""`) **[D]** |
| `clientTxnId` | hayır ama önerilir | çift gönderime karşı (§ yukarı) |

Web istemcisinin kur kaynağı (Gözcü için örnek): `https://api.exchangerate-api.com/v4/latest/TRY`
(ters çevir), yedek `https://api.frankfurter.dev/v1/latest?base=<CUR>&symbols=TRY` (index.html:6992-7009) **[K]**.

### 3.2 `logTouch` — satın almayan görüşme **[D]**
```json
{"data":{"pid":"<pid>","phone":"+41790000001","acc":"Lara","want":"sohbet",
 "bankSeen":true,"bank":"Ziraat","fiyatListesi":"Fiyat listesi 2026","outcome":"nofollow","kaynak":"elle"}}
```
→ `{"result":{"ok":true}}`.

| Alan | Kural / hata |
|---|---|
| `phone` | yok/geçersiz → `Geçerli numara girin.` |
| `acc` | yok → `Hangi hesap? zorunlu.` · tanımsız → `Tanımsız hesap: …` |
| `want` (≤120) | yok → `Müşterinin ne istediğini yazın.` |
| `bankSeen` + `bank` | `bankSeen:true` iken banka yok/tanımsız → `Müşterinin gördüğü banka seçilmelidir. Bankalar: Ziraat, Akbank` |
| `fiyatListesi` | satıştaki kuralın aynısı |
| `outcome` | `refused`·`negative`·`nofollow`·`bought`; tanımsız değer hata vermez → `refused` **[D]** |
| `wantKod`, `kaynak` (`ai`/`elle`), `oturumId` | isteğe bağlı; tanımsız değer sessizce düşer **[K]** |

### 3.3 Engel ve kırmızı çizgi **[D]**
- `blockCustomer {pid, op:"block"|"unblock", phone, note}` → `{ok:true}`; kartta `blocked:true, blockNote`.
  Kaldırma yalnız yönetici/ortak.
- Engelli numaraya **satış da görüşme de kabul edilir** (engel uyarıdır, para kapısı değil).
- `aiProfil.kirmiziCizgi` `yas` veya `zorlama` ise `addTxn` reddeder:
  `{"status":"FAILED_PRECONDITION","message":"Bu numarada 18 YAŞ ALTI sinyali kayıtlı — satış kaydedilemez. …","details":{"kirmiziCizgi":"yas","itirazDurum":""}}`;
  `logTouch` bilerek açık kalır (`ok:true`). Emülatörde hüküm kartı Firestore emülatörüne doğrudan
  yazılarak kuruldu: `setAiKirmizi` yalnız İNDİRİR (`Bu yol yalnız hükmü İNDİRİR. …`) ve kart yoksa
  `Müşteri kartı bulunamadı.` döner.

## 4. Numara kuralı **[D]**

- Müşteri belge kimliği = `canonPhone(v)` (`functions/lib/core.js:358`), `normPhone` DEĞİL:
  1. yalnız rakamlar (`+`, boşluk, tire, parantez atılır), en çok 20 hane;
  2. 12 hane ve `90` ile başlıyorsa son 10 hane (`+90 555 111 22 33` → `5551112233`);
  3. 11 hane ve `0` ile başlıyorsa son 10 hane (`0555 111 22 33` → `5551112233`);
  4. aksi hâlde rakamların kendisi (`+41 79 123 45 67` → `41791234567`).
- `normPhone(v)` (`core.js:345`: rakam ve `+` kalır, 20 karakter) yalnız kartın görünen `phone` alanını
  ilk yazımda üretir.
- `tail` = son 4 rakam (arama indeksi).
- Dikkat: `0041 79 …` biçimi `0041…` olarak kalır (13 hane, kural 2/3'e girmez) → `41…` ile AYNI KART
  DEĞİL **[K]**. Gözcü numarayı `+` biçiminde göndermeli.

## 5. ENGELLE uyarısı — istemcide aynen hesaplama (`functions/lib/musteri.js alimYokRiski`) **[K]**

Girdi: kart (`count`, `purchases`, `touches[].{acc, outcome, want, atMs}`) + eşik
(`projects/{pid}.musteriEngelEsik`; yok/boş/geçersiz/20'den büyük → 4; 0 = kapalı).
1. `alimVar = count > 0 || purchases.length > 0`.
2. `outcome == "bought"` olan görüşmelerin hesapları "alınan" kümesi (boş hesap adı → `"Hesapsız"`).
3. Kalan görüşmelerin farklı hesap adları → `hesaplar`.
4. `neden` = en büyük `atMs`'li görüşmenin boş olmayan `want`'ı; `sonMs` = o `atMs`.
5. `engel = !alimVar && esik > 0 && hesaplar.length >= esik`.
Web istemcisi aynı kuralı `_musteriRiski` (index.html:11680) ile uygular; Payda'da ikisi ayrışırsa kapı kırılır.

## 6. App Check **[K]**

- Kapı `functions/lib/core.js` `wrap`: yalnız `PAYDA_APPCHECK === "1"` iken App Check'siz isteği
  `failed-precondition` ile reddeder; aksi hâlde yalnız `fn.noappcheck` günlüğü yazar.
- Emülatörde zorlanmıyor; günlükte `fn.noappcheck createProject/setShared …` görüldü **[D]**.
- Canlı: `deploy.sh` bayrağı `functions/.env.payda-platform`'dan okur/yazar; depodaki dosyada
  `PAYDA_APPCHECK=0`. Son functions dağıtımı `.deploy-log`'da 2026-09-27 08:36 (a906a1f). Yani depo
  durumuna göre canlıda callable App Check **zorlanmıyor**. Canlıya istek atılmadığı için bu
  doğrulanmadı; Firestore için konsoldaki App Check zorlaması da koddan görülemez **[DOĞRULANAMADI]**.

## 7. Doğrulama koşusu (2026-11-29, emülatör)

```bash
# giriş
curl -s -X POST 'http://127.0.0.1:9099/identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=k' \
  -H 'content-type: application/json' -d '{"email":"demo@gozcu.test","password":"Gozcu-Demo-2026","returnSecureToken":true}'
# → {kind, localId, email, idToken(489 krk), registered, refreshToken, expiresIn:"3600"}

# proje oku
curl -s "$FS/projects/$PID" -H "authorization: Bearer $TOK"
# → accounts [Lara, Mia] · banks [{id,name:Ziraat,group:""},{…Akbank}] · saleCats · tones · fiyatListeBasliklari

# satış (yeni numara, Akbank, Mia)
curl -s -X POST "$FN/addTxn" -H "authorization: Bearer $TOK" -H 'content-type: application/json' \
  -d '{"data":{"pid":"'$PID'","type":"sale","clientTxnId":"gozcu-dogrula-1","data":{"amount":70,"cur":"CHF","rateTry":46,"acc":"Mia","cat":"Video","tone":"Samimi","platform":"Akbank","fiyatListesi":"Fiyat listesi 2026","customerPhone":"+41790000001","note":"gözcü doğrulama"}}}'
# → {"result":{"id":"RRVieVLpZB8zH7tJf8UT"}}   tekrar → {"result":{"id":"RRVie…","duplicate":true}}
# txn satırı: amount 70 · cur CHF · rateTry 46 · amountTry 3220 · customerPhone "41790000001" · platform Akbank

# görüşme
curl -s -X POST "$FN/logTouch" … -d '{"data":{"pid":"'$PID'","phone":"+41790000001","acc":"Lara","want":"sohbet","bankSeen":true,"bank":"Ziraat","fiyatListesi":"Fiyat listesi 2026","outcome":"nofollow","kaynak":"elle"}}'
# → {"result":{"ok":true}}

# kart
curl -s "$FS/projects/$PID/customers/41790000001" -H "authorization: Bearer $TOK"
# → count "1" · touches 1 · (blocked yok · kirmiziCizgi yok)
```
