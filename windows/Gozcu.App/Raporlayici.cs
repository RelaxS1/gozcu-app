using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Hata raporlayıcı (raporlar/PROTOKOL.md): çökme, hata satırı, iş görmeyen özellik (Payda okuma), günlük nabız ve istenince tam tanı
/// arka planda geliştiriciye gider. Kullanıcıya pencere/balon gösterilmez. Numara, e-posta, mesaj, kişi adı gönderilmez (maskelenir).
/// Gönderilemeyen rapor diskte bekler; 2 dakikada bir yeniden denenir. Sunucu istemciye yalnız yazma (ekleme) izni verir.
/// </summary>
public static class Raporlayici
{
    public const string GercekAdres = "https://gozcu-raporlar-default-rtdb.europe-west1.firebasedatabase.app";
    static readonly TimeSpan Aralik = TimeSpan.FromMinutes(2), NabizAraligi = TimeSpan.FromHours(20);
    const int KuyrukSiniri = 50, KaraKutuSiniri = 400, OkumaOlaySiniri = 200;

    static readonly object kilit = new();
    static readonly LinkedList<string> karaKutu = new(), okumaOlaylari = new();
    static string? adres;
    static string kok = "", kurulum = "";
    static Durum durum = new();
    static Timer? zamanlayici;
    static HttpClient? http;
    static int gonderiliyor;
    static readonly DateTime acilis = DateTime.Now;

    /// <summary>Ayar (Genel → Gizlilik → "Hata raporlarını otomatik gönder"); kabuk açılınca canlı ayar nesnesine bağlanır.</summary>
    public static AppSettings? Ayar { get; set; }
    /// <summary>Tanı raporuna eklenecek kabuk bilgisi (görülen sohbet pencereleri, Payda durumu…).</summary>
    public static Func<JsonObject>? KabukBilgisi { get; set; }

    public static bool Etkin => adres is not null && (Ayar?.SendReports ?? true);
    public static string Surum { get; } = SurumAdi();
    public static string Kurulum => kurulum;

    sealed class Durum
    {
        public RaporSiniri Sinir { get; set; } = new();
        public DateTime SonNabiz { get; set; }
        public string? SonNabizSurum { get; set; }
        public string? SonKomut { get; set; }
        public Dictionary<string, int> Okuma { get; set; } = new();
    }

    static string SurumAdi()
    {
        var bilgi = typeof(Raporlayici).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Updater.CurrentVersion;
        var arti = bilgi.IndexOf('+');
        return arti > 0 && bilgi.Length > arti + 8 ? bilgi[..(arti + 8)] : bilgi;
    }

    // ---------- Açma / kapama ----------

    /// <summary>
    /// Normal açılışta çağrılır. Adres verilmezse: GOZCU_RAPOR_ADRESI ("kapali" → hiç çalışmaz, başka değer → o adres),
    /// GitHub Actions'ta kapalı, değilse gerçek sunucu. Sınama kendi sahte sunucusunu ve klasörünü verir.
    /// </summary>
    public static void Baslat(string? verilenAdres = null, string? verilenKok = null, bool zamanla = true)
    {
        var secilen = verilenAdres;
        if (secilen is null)
        {
            var ortam = Environment.GetEnvironmentVariable("GOZCU_RAPOR_ADRESI");
            if (string.Equals(ortam, "kapali", StringComparison.OrdinalIgnoreCase)) return;
            if (!string.IsNullOrWhiteSpace(ortam)) secilen = ortam;
            else if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") return;
            else secilen = GercekAdres;
        }
        lock (kilit)
        {
            kok = verilenKok ?? Path.Combine(AppPaths.Root, "raporlar");
            Directory.CreateDirectory(Path.Combine(kok, "kuyruk"));
            kurulum = KurulumKimligi();
            durum = DurumOku();
            http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            adres = secilen.TrimEnd('/');
        }
        if (zamanla)
        {
            zamanlayici = new Timer(_ => _ = IsleAsync(), null, TimeSpan.FromSeconds(20), Aralik);
            Kaynak.Baslat();
        }
    }

    public static void Durdur()
    {
        Kaynak.Durdur();
        zamanlayici?.Dispose();
        zamanlayici = null;
        lock (kilit)
        {
            if (adres is not null) DurumYaz();
            adres = null;
            karaKutu.Clear();
            okumaOlaylari.Clear();
            okuma = default;
        }
    }

    static string KurulumKimligi()
    {
        var dosya = Path.Combine(AppPaths.Root, "kurulum.txt");
        try
        {
            if (File.Exists(dosya) && File.ReadAllText(dosya).Trim() is { Length: >= 8 and <= 40 } mevcut) return mevcut;
            var yeni = Guid.NewGuid().ToString();
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(dosya, yeni);
            return yeni;
        }
        catch { return "gecici-" + Guid.NewGuid().ToString("N")[..12]; }
    }

    // Türkçe harfler ve "…" kaçışsız gider (rapor küçük ve okunur kalır).
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static Durum DurumOku()
    {
        try { return JsonSerializer.Deserialize<Durum>(File.ReadAllText(Path.Combine(kok, "durum.json"))) ?? new Durum(); }
        catch { return new Durum(); }
    }

    static void DurumYaz()
    {
        try { File.WriteAllText(Path.Combine(kok, "durum.json"), JsonSerializer.Serialize(durum, Json)); }
        catch { /* durum yazılamazsa sınırlar yalnız bu oturumda geçerli */ }
    }

    // ---------- Olay girişleri ----------

    /// <summary>Her günlük satırı (Log.Write) buradan geçer: kara kutuya girer; hata belirtiyorsa "hata" raporu olur.</summary>
    public static void Gozle(string satir)
    {
        if (!Etkin || string.IsNullOrWhiteSpace(satir)) return;
        var temiz = RaporMetni.Maskele(satir);
        lock (kilit) Ekle(karaKutu, $"{DateTime.Now:HH:mm:ss} {temiz}", KaraKutuSiniri);
        // Çökmeler kendi yolundan gelir; raporlayıcının kendi satırları rapor olmaz (döngü olmasın).
        if (satir.StartsWith("rapor:", StringComparison.Ordinal) || satir.StartsWith("beklenmeyen hata", StringComparison.Ordinal)
            || satir.StartsWith("gözlenmeyen görev hatası", StringComparison.Ordinal) || !RaporMetni.HataSatiri(satir)) return;
        var (alan, ileti) = RaporMetni.Ayir(satir);
        Gonder(RaporTuru.Hata, RaporMetni.Imza(alan, ileti), temiz, izUret: () => Iz(150, 40));
    }

    /// <summary>Yakalanmamış hata. Ölümcülse yalnız diske yazılır (süreç kapanıyor); bir sonraki açılışta gönderilir.</summary>
    public static void Cokme(object? hata, bool olumcul)
    {
        if (!Etkin) return;
        try
        {
            var ex = hata as Exception;
            var tur = ex?.GetType().FullName ?? hata?.GetType().FullName ?? "bilinmeyen";
            var yer = ex?.StackTrace?.Split('\n').Select(s => s.Trim()).FirstOrDefault(s => s.Contains("Gozcu.", StringComparison.Ordinal)) ?? "";
            yer = Regex.Replace(yer, @" in .*$", "");
            var ozet = $"{(olumcul ? "ÇÖKTÜ" : "yakalanmamış hata")} · {ex?.GetType().Name ?? tur}: {RaporMetni.Maskele(ex?.Message ?? hata?.ToString())}";
            var ek = new JsonObject { ["istisna"] = RaporMetni.Bas(RaporMetni.Maskele(hata?.ToString()), 20_000), ["olumcul"] = olumcul };
            Gonder(RaporTuru.Cokme, RaporMetni.Imza("cokme", $"{tur} @ {yer}"), ozet, izUret: () => Iz(200, 60), ekUret: () => ek, hemenGonderme: olumcul);
        }
        catch { /* raporlayıcı hiçbir zaman ikinci bir hataya yol açmaz */ }
    }

    /// <summary>İş görmeyen özellik (ör. Payda başlığı okunamıyor). Sınır: aynı imza saatte bir.</summary>
    public static void Eksik(string imza, string ozet, Func<JsonObject>? ekUret = null) =>
        Gonder(RaporTuru.Eksik, imza, RaporMetni.Maskele(ozet), izUret: () => Iz(150, 80), ekUret: ekUret);

    // ---------- Payda okuma izleme (sohbet izleyici iş parçacığından) ----------

    struct OkumaDurumu
    {
        public string? Son;
        public DateTime? BelirsizBas, BaslikYokBas, GorunumYokBas;
        public Queue<int>? Sureler;
    }
    static OkumaDurumu okuma;
    static readonly Regex SureDeseni = new(@"· (\d+) ms ·", RegexOptions.Compiled);
    static readonly Regex SayfaDeseni = new(@"sayfa: ([^·]+)", RegexOptions.Compiled);

    /// <summary>İzleyicinin her ham okuması. Durum değişince kara kutuya yazar; uzun süren aksaklık "eksik" raporu olur.</summary>
    /// <summary>En son okunan sohbet penceresi: tanı isteği geldiğinde sohbet önde olmasa da onun dökümü alınır.</summary>
    static IntPtr sonSohbet;

    public static void PaydaOkuma(ChatIdentity? chat, IntPtr hwnd)
    {
        if (!Etkin) return;
        if (chat is null) { okuma.BelirsizBas = okuma.BaslikYokBas = okuma.GorunumYokBas = null; okuma.Son = null; return; }
        sonSohbet = hwnd;
        var hesap = chat.AccountKey.Length > 0 ? $"{chat.AppName} · {chat.AccountKey}" : chat.AppName;
        OkumaIsle(hesap, chat.Phone, chat.ChatName, ChatReader.LastTrace, DateTime.Now, hwnd);
    }

    /// <summary>Saf okuma mantığı (sınama zamanı verebilsin diye ayrı).</summary>
    internal static void OkumaIsle(string hesap, string? numara, string? ad, string iz, DateTime simdi, IntPtr hwnd)
    {
        var belirsiz = iz.Contains("kesin değil", StringComparison.Ordinal);
        var durumAdi = belirsiz ? "açık hesap belirsiz" : numara is not null ? (PaydaPhone.IsUsername(numara) ? "kullanıcı adı" : "numara …" + new string(numara.Where(char.IsDigit).TakeLast(2).ToArray()))
            : ad is not null ? "ad var" : "okunamadı";
        var sure = SureDeseni.Match(iz) is { Success: true } m ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
        var nasil = SayfaDeseni.Match(iz) is { Success: true } s ? s.Groups[1].Value.Trim() : "";
        lock (kilit)
        {
            Say(belirsiz ? "belirsiz" : numara is not null || ad is not null ? "okundu" : "okunamadi");
            if (sure >= 0) { Say("ms_toplam", sure); Say("ms_adet"); }
            var anahtar = $"{hesap}|{durumAdi}";
            if (anahtar != okuma.Son)
            {
                okuma.Son = anahtar;
                // Numarasız okumada (ad / okunamadı) okumanın izi de yazılır: "sorun var" denince nedeni görülsün.
                var ayrinti = numara is null && !belirsiz ? " ‖ " + RaporMetni.Bas(RaporMetni.Maskele(iz), 400) : "";
                Ekle(okumaOlaylari, $"{simdi:HH:mm:ss} {hesap}: {durumAdi}{(nasil.Length > 0 ? " · " + nasil : "")}{(sure >= 0 ? $" · {sure} ms" : "")}{ayrinti}", OkumaOlaySiniri);
            }
        }
        okuma.BelirsizBas = belirsiz ? okuma.BelirsizBas ?? simdi : null;
        // Sohbet açık (yazı kutusu bulundu) ama ne numara ne ad: sohbet seçilmemiş ana ekran sayılmasın diye yazı kutusu şart.
        var baslikYok = !belirsiz && numara is null && ad is null && !iz.Contains("yazı kutusu yok", StringComparison.Ordinal)
            && iz.Contains("yazı kutusu", StringComparison.Ordinal);
        okuma.BaslikYokBas = baslikYok ? okuma.BaslikYokBas ?? simdi : null;
        // Sohbet sayfası hiç bulunamıyor (WhatsApp masaüstü: WebView2 ağacı pencereye bağlı değil). Döküm O ANDA, pencere
        // öndeyken alınır: odak zinciri ve ağaç ancak böyle görülür (tanı isteği geldiğinde başka pencere önde olabiliyor).
        var gorunumYok = !belirsiz && numara is null && ad is null && iz.Contains("açık görünüm YOK", StringComparison.Ordinal);
        okuma.GorunumYokBas = gorunumYok ? okuma.GorunumYokBas ?? simdi : null;
        if (sure >= 0)
        {
            okuma.Sureler ??= new Queue<int>();
            okuma.Sureler.Enqueue(sure);
            while (okuma.Sureler.Count > 30) okuma.Sureler.Dequeue();
        }

        if (okuma.BelirsizBas is { } b && simdi - b >= TimeSpan.FromSeconds(10))
            Eksik("payda-okuma/hesap-belirsiz", $"{hesap}: açık hesap {(int)(simdi - b).TotalSeconds} sn belirlenemedi (Ferdium'da üst üste hesaplar)", () => OkumaEki(iz, hwnd));
        if (okuma.BaslikYokBas is { } y && simdi - y >= TimeSpan.FromSeconds(30))
            Eksik("payda-okuma/baslik-yok", $"{hesap}: sohbet açık ama başlıktaki numara/ad {(int)(simdi - y).TotalSeconds} sn okunamadı", () => OkumaEki(iz, hwnd));
        if (okuma.GorunumYokBas is { } g && simdi - g >= TimeSpan.FromSeconds(30))
            Eksik("payda-okuma/gorunum-yok", $"{hesap}: sohbet sayfası {(int)(simdi - g).TotalSeconds} sn bulunamadı (açık görünüm yok)", () => OkumaEki(iz, hwnd));
        if (okuma.Sureler is { Count: 30 } q && q.OrderBy(x => x).ElementAt(15) is var ortanca && ortanca > 1500)
            Eksik("payda-okuma/yavas", $"{hesap}: başlık okuma yavaş (ortanca {ortanca} ms)", () => OkumaEki(iz, hwnd));
    }

    static JsonObject OkumaEki(string iz, IntPtr hwnd)
    {
        var ek = new JsonObject
        {
            ["sonOkuma"] = RaporMetni.Maskele(iz),
            ["sonListe"] = RaporMetni.Maskele(ChatReader.LastListTrace),
        };
        if (hwnd != IntPtr.Zero)
        {
            try { ek["taniDokumu"] = RaporMetni.Bas(RaporMetni.Maskele(ChatDiagnostics.Dump(hwnd)), 15_000); }
            catch (Exception e) { ek["taniDokumu"] = "alınamadı: " + e.GetType().Name; }
        }
        return ek;
    }

    static void Say(string anahtar, int artis = 1) => durum.Okuma[anahtar] = durum.Okuma.GetValueOrDefault(anahtar) + artis;

    static void Ekle(LinkedList<string> liste, string satir, int sinir)
    {
        liste.AddLast(satir);
        while (liste.Count > sinir) liste.RemoveFirst();
    }

    static string Iz(int satir, int okumaSatiri)
    {
        lock (kilit)
        {
            var sb = new StringBuilder();
            sb.AppendLine("--- son olaylar");
            foreach (var s in karaKutu.Skip(Math.Max(0, karaKutu.Count - satir))) sb.AppendLine(s);
            if (okumaOlaylari.Count > 0)
            {
                sb.AppendLine("--- Payda okuma olayları");
                foreach (var s in okumaOlaylari.Skip(Math.Max(0, okumaOlaylari.Count - okumaSatiri))) sb.AppendLine(s);
            }
            return sb.ToString();
        }
    }

    // ---------- Rapor oluşturma ve kuyruk ----------

    static void Gonder(RaporTuru tur, string imza, string ozet, Func<string>? izUret = null, Func<JsonObject>? ekUret = null,
        string? istek = null, bool hemenGonderme = false, string? surumEki = null)
    {
        if (!Etkin) return;
        int sayi;
        lock (kilit)
        {
            var (gonder, kac) = durum.Sinir.Izin(tur, imza, DateTime.Now);
            if (!gonder) return;
            sayi = kac;
        }
        try
        {
            var rapor = new JsonObject
            {
                ["tur"] = RaporMetni.Ad(tur),
                ["platform"] = "windows",
                ["surum"] = RaporMetni.Bas(Surum + (surumEki ?? ""), 64),
                ["kurulum"] = kurulum,
                ["cihaz"] = RaporMetni.Bas(Environment.MachineName, 64),
                ["os"] = RaporMetni.Bas($"Windows {Environment.OSVersion.Version}", 120),
                ["zaman"] = new JsonObject { [".sv"] = "timestamp" },
                ["olay"] = RaporMetni.Bas(DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture), 40),
                ["imza"] = RaporMetni.Bas(imza, RaporMetni.ImzaSiniri),
                ["ozet"] = RaporMetni.Bas(ozet, RaporMetni.OzetSiniri),
                ["sayi"] = sayi,
            };
            if (izUret?.Invoke() is { Length: > 0 } iz) rapor["iz"] = RaporMetni.Son(RaporMetni.Maskele(iz), RaporMetni.IzSiniri);
            if (ekUret?.Invoke() is { } ek) rapor["ek"] = RaporMetni.Bas(ek.ToJsonString(Json), RaporMetni.EkSiniri);
            if (istek is not null) rapor["istek"] = RaporMetni.Bas(istek, 40);
            var id = RaporMetni.Kimlik(kurulum, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Random.Shared);
            Kuyruga(id, rapor.ToJsonString(Json));
            lock (kilit) DurumYaz();
            if (!hemenGonderme) _ = Task.Run(KuyruguGonderAsync);
        }
        catch { /* rapor hazırlanamazsa sessizce geçilir */ }
    }

    static void Kuyruga(string id, string json)
    {
        var klasor = Path.Combine(kok, "kuyruk");
        Directory.CreateDirectory(klasor);
        File.WriteAllText(Path.Combine(klasor, id + ".json"), json, new UTF8Encoding(false));
        var dosyalar = new DirectoryInfo(klasor).GetFiles("*.json").OrderBy(f => f.LastWriteTimeUtc).ToList();
        foreach (var eski in dosyalar.Take(Math.Max(0, dosyalar.Count - KuyrukSiniri))) try { eski.Delete(); } catch { }
    }

    public static int KuyrukSayisi => Directory.Exists(Path.Combine(kok, "kuyruk")) ? Directory.GetFiles(Path.Combine(kok, "kuyruk"), "*.json").Length : 0;

    /// <summary>Kuyruktakileri sırayla gönderir; ağ yoksa ya da sunucu geçici hata verirse durur, sonra yeniden dener.</summary>
    public static async Task KuyruguGonderAsync()
    {
        if (adres is not { } hedef || http is null || Interlocked.Exchange(ref gonderiliyor, 1) == 1) return;
        try
        {
            var klasor = Path.Combine(kok, "kuyruk");
            if (!Directory.Exists(klasor)) return;
            foreach (var dosya in new DirectoryInfo(klasor).GetFiles("*.json").OrderBy(f => f.LastWriteTimeUtc))
            {
                int? kod;
                try
                {
                    var govde = await File.ReadAllTextAsync(dosya.FullName);
                    using var yanit = await http.PutAsync($"{hedef}/raporlar/{Path.GetFileNameWithoutExtension(dosya.Name)}.json",
                        new StringContent(govde, Encoding.UTF8, "application/json"));
                    kod = (int)yanit.StatusCode;
                }
                catch { kod = null; }
                if (!RaporMetni.KuyruktanSil(kod)) break;
                try { dosya.Delete(); } catch { }
            }
        }
        finally { Volatile.Write(ref gonderiliyor, 0); }
    }

    // ---------- Zamanlı işler: nabız, kuyruk, komut ----------

    public static async Task IsleAsync()
    {
        if (!Etkin) return;
        try
        {
            NabizGerekirse();
            await KuyruguGonderAsync();
            await KomutYoklaAsync();
        }
        catch (Exception e) { Log.Write("rapor: zamanlı iş " + e.GetType().Name); }
    }

    static void NabizGerekirse()
    {
        bool gerek;
        lock (kilit) gerek = durum.SonNabizSurum != Surum || DateTime.Now - durum.SonNabiz >= NabizAraligi;
        if (!gerek) return;
        Dictionary<string, int> bekleyen, okumaSayilari;
        lock (kilit)
        {
            durum.SonNabiz = DateTime.Now;
            durum.SonNabizSurum = Surum;
            bekleyen = durum.Sinir.BekleyenleriAl();
            okumaSayilari = new Dictionary<string, int>(durum.Okuma);
            durum.Okuma.Clear();
        }
        var calisma = DateTime.Now - acilis;
        Gonder(RaporTuru.Nabiz, "nabiz", $"nabız · {Surum} · {(int)calisma.TotalHours} sa {calisma.Minutes} dk açık", ekUret: () =>
        {
            var ek = new JsonObject
            {
                ["calismaDk"] = (int)calisma.TotalMinutes,
                ["bekleyenTekrarlar"] = JsonSerializer.SerializeToNode(bekleyen),
                ["paydaOkuma"] = JsonSerializer.SerializeToNode(okumaSayilari),
                ["kuyruk"] = KuyrukSayisi,
            };
            if (AyarOzeti() is { } a) ek["ayarlar"] = a;
            try { ek["kaynak"] = Kaynak.Ozet(); } catch (Exception e) { ek["kaynak"] = e.GetType().Name; }
            return ek;
        });
    }

    static async Task KomutYoklaAsync()
    {
        if (adres is not { } hedef || http is null) return;
        foreach (var yer in new[] { kurulum, "hepsi" })
        {
            JsonNode? komut;
            string? id, istek;
            try
            {
                var metin = await http.GetStringAsync($"{hedef}/komutlar/{Uri.EscapeDataString(yer)}.json");
                komut = JsonNode.Parse(metin);
                id = (komut?["id"] as JsonValue)?.TryGetValue<string>(out var i) == true ? i : null;
                istek = (komut?["istek"] as JsonValue)?.TryGetValue<string>(out var t) == true ? t : null;
            }
            catch { continue; }
            if (komut is null || id is not { Length: > 0 } || istek != "tani") continue;
            lock (kilit)
            {
                if (durum.SonKomut == id) continue;
                durum.SonKomut = id;
                DurumYaz();
            }
            // Bir günden eski "hepsi" isteği yeni kurulumlarda yanıtlanmaz.
            if (komut["zaman"] is JsonValue z && z.TryGetValue<long>(out var ms)
                && DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(ms) > TimeSpan.FromDays(1)) continue;
            Tani(id);
        }
    }

    /// <summary>Geliştiricinin istediği tam döküm: son günlük, Payda okuma olayları, açık sohbetin tanı dökümü, ayar özeti.</summary>
    static void Tani(string istek, string? surumEki = null, bool bekle = false)
    {
        Gonder(RaporTuru.Tani, "tani/" + istek, "tanı isteği yanıtı", istek: istek, surumEki: surumEki, hemenGonderme: bekle, izUret: () =>
        {
            var sb = new StringBuilder();
            try
            {
                if (File.Exists(AppPaths.Log))
                {
                    sb.AppendLine("--- gozcu.log (son 300 satır)");
                    foreach (var s in File.ReadLines(AppPaths.Log).TakeLast(300)) sb.AppendLine(s);
                }
            }
            catch (Exception e) { sb.AppendLine("günlük okunamıyor: " + e.GetType().Name); }
            sb.Append(Iz(0, OkumaOlaySiniri));
            return sb.ToString();
        }, ekUret: () =>
        {
            var ek = new JsonObject
            {
                ["sonOkuma"] = RaporMetni.Maskele(ChatReader.LastTrace),
                ["sonListe"] = RaporMetni.Maskele(ChatReader.LastListTrace),
                ["calismaDk"] = (int)(DateTime.Now - acilis).TotalMinutes,
                ["kuyruk"] = KuyrukSayisi,
            };
            if (AyarOzeti() is { } a) ek["ayarlar"] = a;
            try { if (KabukBilgisi?.Invoke() is { } k) ek["kabuk"] = k; } catch (Exception e) { ek["kabuk"] = e.GetType().Name; }
            if (AdHafizasi() is { } ah) ek["adHafizasi"] = ah;
            // "Fan çok çalışıyor": şu anki 1,5 sn + son 10 dk; en çok işlemci/bellek kullanan uygulamalar ve Gözcü'nün payı.
            try { ek["kaynak"] = Kaynak.Ozet(anlik: Kaynak.AnlikOlc(TimeSpan.FromSeconds(1.5))); }
            catch (Exception e) { ek["kaynak"] = e.GetType().Name; }
            var on = Native.GetForegroundWindow();
            var onde = on != IntPtr.Zero && ChatReader.ChatApp(on) is not null;
            // Sohbet önde değilse en son okunan sohbet penceresi (kullanıcı o an başka penceredeyken de neden görülsün).
            var hedef = onde ? on : sonSohbet != IntPtr.Zero && Native.IsWindow(sonSohbet) ? sonSohbet : IntPtr.Zero;
            if (hedef != IntPtr.Zero)
                ek["taniDokumu"] = (onde ? "" : "(sohbet penceresi önde değildi; noktalar başka pencereye değebilir)\n")
                    + RaporMetni.Bas(RaporMetni.Maskele(MtaIcinde(() => ChatDiagnostics.Dump(hedef), TimeSpan.FromSeconds(8))), 15_000);
            return ek;
        });
    }

    /// <summary>
    /// Ada kaydedilmiş numaralar, kişisel veri olmadan: adın biçimi (harf → x), numaranın son 2 rakamı, gün/düğme yazısı mı.
    /// Bir "ada" bağlı numara her sohbete yapışıyorsa buradan görülür.
    /// </summary>
    static JsonArray? AdHafizasi()
    {
        if (Ayar is not { } a || a.NameToPhone.Count == 0) return null;
        var liste = new JsonArray();
        foreach (var (anahtar, numara) in a.NameToPhone.Take(60))
        {
            var bol = anahtar.Split('|');
            var ad = bol[^1];
            var bicim = new string(ad.Take(40).Select(c => char.IsLetter(c) ? 'x' : char.IsDigit(c) ? '9' : c).ToArray());
            var hesap = bol.Length >= 3 ? bol[1] : "(hesapsız)";
            var ayni = a.NameToPhone.Values.Count(v => v == numara);
            liste.Add($"{bol[0]} · {hesap} · {bicim} → {(numara.Length == 0 ? "aynı adlı birden çok kişi" : PaydaPhone.IsUsername(numara) ? "kullanıcı adı" : "…" + new string(numara.Where(char.IsDigit).TakeLast(2).ToArray()))}"
                + $"{(ayni > 1 ? $" ({ayni} ada bağlı)" : "")}{(Gozcu.Core.ChatHeader.NotAName(ad) ? " · GÜN/DÜĞME YAZISI" : "")}");
        }
        return liste;
    }

    static JsonObject? AyarOzeti()
    {
        if (Ayar is not { } a) return null;
        return new JsonObject
        {
            ["ortam"] = a.Environment,
            ["kart"] = a.ShowCustomerCard,
            ["listeIsaretleri"] = a.ShowListBadges,
            ["canliYenileme"] = a.LiveRefresh,
            ["hesapEslemeSayisi"] = a.AccountMap.Count,
            ["noktalama"] = a.SentenceFixEnabled,
        };
    }

    /// <summary>UI Automation çağrıları MTA iş parçacığında; takılırsa beklenmez.</summary>
    static string MtaIcinde(Func<string> is_, TimeSpan sure)
    {
        string sonuc = "zaman aşımı";
        var t = new Thread(() => { try { sonuc = is_(); } catch (Exception e) { sonuc = "alınamadı: " + e.GetType().Name; } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        t.Join(sure);
        return sonuc;
    }

    // ---------- Uçtan uca deneme (yalnız geliştirici/CI) ----------

    /// <summary>
    /// `Gozcu.exe --rapor-dene &lt;adres&gt; [sonuç dosyası]`: geçici klasörle tek bir tanı raporu gönderir, komutu bir kez yoklar.
    /// Uygulama konsolsuz (WinExe) olduğu için sonuç dosyaya da yazılır.
    /// </summary>
    public static int Dene(string hedef, string? sonucDosyasi = null)
    {
        var cikti = new StringBuilder();
        void Yaz(string satir) { cikti.AppendLine(satir); Console.WriteLine(satir); }
        AppPaths.Root = Path.Combine(Path.GetTempPath(), "gozcu-rapor-dene-" + Guid.NewGuid().ToString("N")[..8]);
        Baslat(hedef, zamanla: false);
        Ayar = new AppSettings();
        Log.Write("rapor denemesi: Gözcü başladı " + Surum);
        Log.Write("deneme: numara +41 79 123 45 67 maskelenmeli");
        OkumaIsle("WhatsApp", "+41791234567", null, "12:00:00 · 25 ms · sayfa: odak · kapsamlı okuma → numara …67, ad yok", DateTime.Now, IntPtr.Zero);
        Tani("deneme-" + Guid.NewGuid().ToString("N")[..8], surumEki: "-sinama", bekle: true);
        var dosya = Directory.GetFiles(Path.Combine(kok, "kuyruk"), "*.json").FirstOrDefault();
        var id = dosya is null ? "?" : Path.GetFileNameWithoutExtension(dosya);
        int? kod = null;
        try
        {
            using var yanit = http!.PutAsync($"{adres}/raporlar/{id}.json", new StringContent(File.ReadAllText(dosya!), Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            kod = (int)yanit.StatusCode;
        }
        catch (Exception e) { Yaz("gönderilemedi: " + e.Message); }
        Yaz($"rapor {id} → HTTP {kod?.ToString() ?? "yok"} · kurulum {kurulum} · sürüm {Surum}-sinama");
        try
        {
            var komut = http!.GetStringAsync($"{adres}/komutlar/{kurulum}.json").GetAwaiter().GetResult();
            Yaz($"komut yoklaması: {komut}");
        }
        catch (Exception e) { Yaz("komut yoklanamadı: " + e.Message); }
        Durdur();
        if (sonucDosyasi is not null) try { File.WriteAllText(sonucDosyasi, cikti.ToString(), new UTF8Encoding(true)); } catch { }
        try { Directory.Delete(AppPaths.Root, true); } catch { }
        return kod is >= 200 and < 300 ? 0 : 1;
    }
}
