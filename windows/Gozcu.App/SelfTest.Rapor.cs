using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gozcu.App;

/// <summary>
/// Hata raporlayıcı uçtan uca (raporlar/PROTOKOL.md): yerel sahte sunucuya gerçek HTTP ile gider; gerçek sunucuya YAZMAZ.
/// Maskeleme, sınır, kuyruk + yeniden deneme, 401'de atma, nabız, komutla tanı, Payda okuma aksaklığı, ayar kapalıyken susma.
/// </summary>
public static partial class SelfTest
{
    sealed class SahteSunucu : IDisposable
    {
        readonly TcpListener dinleyici = new(IPAddress.Loopback, 0);
        readonly CancellationTokenSource kapat = new();
        public readonly ConcurrentQueue<(string Yontem, string Yol, string Govde, int Durum)> Istekler = new();
        public volatile int PutDurumu = 200;
        public volatile string KomutYaniti = "null";

        public SahteSunucu()
        {
            dinleyici.Start();
            _ = Task.Run(Dongu);
        }

        public string Adres => $"http://127.0.0.1:{((IPEndPoint)dinleyici.LocalEndpoint).Port}";

        async Task Dongu()
        {
            while (!kapat.IsCancellationRequested)
            {
                TcpClient istemci;
                try { istemci = await dinleyici.AcceptTcpClientAsync(kapat.Token); } catch { return; }
                _ = Task.Run(() => Isle(istemci));
            }
        }

        async Task Isle(TcpClient istemci)
        {
            using (istemci)
            {
                try
                {
                    var akis = istemci.GetStream();
                    var bas = new List<byte>();
                    var tampon = new byte[1];
                    while (!EndsWith(bas, "\r\n\r\n"u8) && await akis.ReadAsync(tampon) == 1) bas.Add(tampon[0]);
                    var baslik = Encoding.ASCII.GetString(bas.ToArray());
                    var ilk = baslik.Split("\r\n")[0].Split(' ');
                    var uzunluk = Regex.Match(baslik, @"Content-Length:\s*(\d+)", RegexOptions.IgnoreCase) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;
                    var govde = new byte[uzunluk];
                    var okunan = 0;
                    while (okunan < uzunluk) { var n = await akis.ReadAsync(govde.AsMemory(okunan)); if (n == 0) break; okunan += n; }
                    var yol = ilk.Length > 1 ? ilk[1] : "";
                    int durum;
                    string yanit;
                    if (ilk[0] == "PUT") { durum = PutDurumu; yanit = durum == 200 ? "{}" : "{\"error\":\"Permission denied\"}"; }
                    else if (yol.StartsWith("/komutlar/hepsi", StringComparison.Ordinal)) { durum = 200; yanit = "null"; }
                    else { durum = 200; yanit = KomutYaniti; }
                    Istekler.Enqueue((ilk[0], yol, Encoding.UTF8.GetString(govde, 0, okunan), durum));
                    var cevap = Encoding.UTF8.GetBytes(yanit);
                    var ust = Encoding.ASCII.GetBytes($"HTTP/1.1 {durum} X\r\nContent-Type: application/json\r\nContent-Length: {cevap.Length}\r\nConnection: close\r\n\r\n");
                    await akis.WriteAsync(ust);
                    await akis.WriteAsync(cevap);
                }
                catch { /* sınama sunucusu: bozuk istek yok sayılır */ }
            }
        }

        static bool EndsWith(List<byte> b, ReadOnlySpan<byte> son)
        {
            if (b.Count < son.Length) return false;
            for (var i = 0; i < son.Length; i++) if (b[b.Count - son.Length + i] != son[i]) return false;
            return true;
        }

        public List<JsonObject> Raporlar(Func<JsonObject, bool>? kosul = null) =>
            Istekler.Where(i => i.Yontem == "PUT" && i.Durum == 200).Select(i => JsonNode.Parse(i.Govde) as JsonObject).OfType<JsonObject>()
                .Where(j => kosul is null || kosul(j)).ToList();

        public void Dispose()
        {
            kapat.Cancel();
            dinleyici.Stop();
        }
    }

    static string Alan(JsonObject j, string ad) => j[ad] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    static async Task<JsonObject?> RaporBekle(SahteSunucu sunucu, Func<JsonObject, bool> kosul, int ms = 6000)
    {
        var bitis = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < bitis)
        {
            if (sunucu.Raporlar(kosul).LastOrDefault() is { } j) return j;
            await Task.Delay(100);
        }
        return null;
    }

    static async Task KuyrukBosalt(int ms = 5000)
    {
        var bitis = Environment.TickCount64 + ms;
        while (Raporlayici.KuyrukSayisi > 0 && Environment.TickCount64 < bitis)
        {
            await Raporlayici.KuyruguGonderAsync();
            if (Raporlayici.KuyrukSayisi > 0) await Task.Delay(150);
        }
    }

    static async Task RaporTest(Report r, string dir)
    {
        using var sunucu = new SahteSunucu();
        var eskiAyar = Raporlayici.Ayar;
        Raporlayici.Ayar = new AppSettings();
        Raporlayici.Baslat(sunucu.Adres, Path.Combine(dir, "rapor"), zamanla: false);
        try
        {
            r.Check(Raporlayici.Etkin && Raporlayici.Kurulum.Length >= 8, "rapor: raporlayıcı sahte sunucuyla açıldı (gerçek sunucuya yazılmaz)", sunucu.Adres);

            // 1) Günlükteki hata satırı → "hata" raporu, numara ve e-posta maskeli.
            Log.Write("ayarlar yazılamadı: IOException +41 79 123 45 67 deneme@ornek.com");
            var hata = await RaporBekle(sunucu, j => Alan(j, "tur") == "hata" && Alan(j, "ozet").Contains("ayarlar yazılamadı"));
            var hataYolu = sunucu.Istekler.FirstOrDefault(i => i.Yontem == "PUT" && i.Govde.Contains("ayarlar yazılamadı")).Yol ?? "";
            r.Check(hata is not null && Alan(hata, "platform") == "windows" && hata["zaman"]?[".sv"]?.ToString() == "timestamp"
                    && Alan(hata, "kurulum") == Raporlayici.Kurulum && Alan(hata, "surum").Length > 0 && Alan(hata, "cihaz").Length > 0
                    && Regex.IsMatch(hataYolu, @"^/raporlar/[A-Za-z0-9-]{10,40}\.json$"),
                "rapor: günlükteki hata satırı arka planda rapor olarak gitti (alanlar protokole uygun)", hata is null ? "gelmedi" : $"{hataYolu} · {Alan(hata, "imza")}");
            r.Check(hata is not null && Alan(hata, "ozet").Contains("…67") && Alan(hata, "ozet").Contains("e-posta") && Alan(hata, "iz").Contains("--- son olaylar"),
                "rapor: numara (…67) ve e-posta maskelendi, son olaylar (iz) eklendi", hata is null ? "" : Alan(hata, "ozet"));

            // 2) Aynı hata hemen yine → gönderilmez (6 saatte bir), sayılır.
            Log.Write("ayarlar yazılamadı: IOException +41 79 123 45 67 deneme@ornek.com");
            await Task.Delay(800);
            r.Check(sunucu.Raporlar(j => Alan(j, "ozet").Contains("ayarlar yazılamadı")).Count == 1, "rapor: aynı hata tekrarı hemen gönderilmedi (sınır)");

            // 3) Sunucu geçici hata verirse rapor kuyrukta bekler, düzelince gider.
            sunucu.PutDurumu = 503;
            Log.Write("erişim: indirme hatası: zaman aşımı");
            await Task.Delay(1200);
            var bekleyen = Raporlayici.KuyrukSayisi;
            sunucu.PutDurumu = 200;
            await KuyrukBosalt();
            r.Check(bekleyen == 1 && Raporlayici.KuyrukSayisi == 0 && sunucu.Raporlar(j => Alan(j, "ozet").Contains("indirme hatası")).Count == 1,
                "rapor: sunucu geçici hatada rapor diskte bekledi, düzelince gitti", $"bekleyen {bekleyen} → {Raporlayici.KuyrukSayisi}");

            // 4) Ölümcül çökme: önce yalnız diske yazılır; sunucu reddederse (401) yeniden denenmez, atılır.
            sunucu.PutDurumu = 401;
            Raporlayici.Cokme(new InvalidOperationException("deneme çökmesi +41 79 123 45 67"), olumcul: true);
            var diskte = Raporlayici.KuyrukSayisi;
            await KuyrukBosalt();
            var reddedilen = sunucu.Istekler.Where(i => i.Yontem == "PUT" && i.Durum == 401).Select(i => i.Govde).LastOrDefault() ?? "";
            r.Check(diskte == 1 && Raporlayici.KuyrukSayisi == 0 && reddedilen.Contains("\"cokme\"") && reddedilen.Contains("…67") && !reddedilen.Contains("123 45 67"),
                "rapor: ölümcül çökme diske yazıldı, gönderildi; 401'de kuyruktan atıldı (sonsuz deneme yok)", $"diskte {diskte}");
            sunucu.PutDurumu = 200;

            // 5) Zamanlı iş: nabız + komutla tam tanı (aynı komut bir kez yanıtlanır).
            sunucu.KomutYaniti = "{\"id\":\"c1sinama\",\"istek\":\"tani\"}";
            await Raporlayici.IsleAsync();
            var nabiz = await RaporBekle(sunucu, j => Alan(j, "tur") == "nabiz");
            var tani = await RaporBekle(sunucu, j => Alan(j, "tur") == "tani" && Alan(j, "istek") == "c1sinama");
            var komutSoruldu = sunucu.Istekler.Any(i => i.Yontem == "GET" && i.Yol == $"/komutlar/{Raporlayici.Kurulum}.json")
                && sunucu.Istekler.Any(i => i.Yontem == "GET" && i.Yol == "/komutlar/hepsi.json");
            r.Check(nabiz is not null && Alan(nabiz, "ek").Contains("bekleyenTekrarlar") && Alan(nabiz, "ek").Contains("kaynak"),
                "rapor: nabız gitti (sürüm, çalışma süresi, sayaçlar, kaynak)",
                nabiz is null ? "gelmedi" : Alan(nabiz, "ozet"));
            r.Check(komutSoruldu && tani is not null && Alan(tani, "iz").Contains("gozcu.log") && Alan(tani, "ek").Contains("sonOkuma")
                && Alan(tani, "ek").Contains("simdi") && Alan(tani, "ek").Contains("enCok"),
                "rapor: geliştiricinin tanı isteği (komut) okundu ve tam tanı (günlük + okuma izi + şu anki kaynak durumu) gönderildi", tani is null ? "gelmedi" : Alan(tani, "ozet"));
            await Raporlayici.IsleAsync();
            await Task.Delay(800);
            r.Check(sunucu.Raporlar(j => Alan(j, "istek") == "c1sinama").Count == 1 && sunucu.Raporlar(j => Alan(j, "tur") == "nabiz").Count == 1,
                "rapor: aynı komut ikinci kez yanıtlanmadı, nabız tekrarlanmadı");

            // 6) Payda okuma aksaklığı: sohbet açık (yazı kutusu var) ama 30 sn başlık okunamıyor → "eksik".
            var t0 = DateTime.Now;
            for (var i = 0; i <= 6; i++)
                Raporlayici.OkumaIsle("Ferdium · Mia", null, null,
                    $"12:00:{i * 5:00} · 30 ms · sayfa: odak, üst üste sayfalar · kapsamlı okuma · bölme yazı kutusu · 9 öğe → numara yok, ad yok",
                    t0.AddSeconds(i * 5), IntPtr.Zero);
            var baslikYok = await RaporBekle(sunucu, j => Alan(j, "imza") == "payda-okuma/baslik-yok");
            r.Check(baslikYok is not null && Alan(baslikYok, "tur") == "eksik" && Alan(baslikYok, "iz").Contains("Ferdium · Mia: okunamadı")
                    && Alan(baslikYok, "ek").Contains("sonOkuma"),
                "rapor: 30 sn okunamayan Payda başlığı 'eksik' olarak gitti (okuma olayları ve iz ekli)", baslikYok is null ? "gelmedi" : Alan(baslikYok, "ozet"));
            var t1 = t0.AddMinutes(1);
            for (var i = 0; i <= 3; i++)
                Raporlayici.OkumaIsle("Ferdium · Destek", null, null, "12:01:00 · 40 ms · açık hesap kesin değil, okunmadı", t1.AddSeconds(i * 4), IntPtr.Zero);
            var belirsiz = await RaporBekle(sunucu, j => Alan(j, "imza") == "payda-okuma/hesap-belirsiz");
            r.Check(belirsiz is not null, "rapor: Ferdium'da 10 sn belirlenemeyen açık hesap 'eksik' olarak gitti", belirsiz is null ? "gelmedi" : Alan(belirsiz, "ozet"));
            Raporlayici.OkumaIsle("WhatsApp", "+41791234567", null, "12:02:00 · 20 ms · sayfa: odak → numara …67, ad yok", t1.AddMinutes(1), IntPtr.Zero);
            Raporlayici.OkumaIsle("WhatsApp", null, null, "12:02:01 · 20 ms · yazı kutusu yok (Pane>Pane) → numara yok, ad yok", t1.AddMinutes(1.1), IntPtr.Zero);
            await Task.Delay(500);
            r.Check(sunucu.Raporlar(j => Alan(j, "tur") == "eksik").Count == 2, "rapor: sohbet seçilmemiş ana ekran (yazı kutusu yok) eksik sayılmadı");
            // WhatsApp masaüstü (EFE, 3.4.1): sohbet sayfası hiç bulunamıyor → 30 sn sonra döküm o anda alınıp "eksik" gider.
            var t2 = t1.AddMinutes(2);
            for (var i = 0; i <= 6; i++)
                Raporlayici.OkumaIsle("WhatsApp", null, null,
                    $"12:03:{i * 5:00} · 40 ms · açık görünüm YOK (pencere şeridi) · şeritte 3 öğe, 0 farklı numara → numara yok, ad yok", t2.AddSeconds(i * 5), IntPtr.Zero);
            var gorunumYok = await RaporBekle(sunucu, j => Alan(j, "imza") == "payda-okuma/gorunum-yok");
            r.Check(gorunumYok is not null && Alan(gorunumYok, "tur") == "eksik" && Alan(gorunumYok, "ek").Contains("sonOkuma"),
                "rapor: 30 sn bulunamayan sohbet sayfası (WhatsApp masaüstü) 'eksik' olarak gitti (okuma izi ekli)", gorunumYok is null ? "gelmedi" : Alan(gorunumYok, "ozet"));

            // 7) Hiçbir raporda açık numara / e-posta yok.
            var hepsi = sunucu.Istekler.Where(i => i.Yontem == "PUT").Select(i => i.Govde).ToList();
            var sizinti = hepsi.Where(g => g.Contains("123 45 67") || g.Contains("791234567") || g.Contains("ornek.com")).ToList();
            r.Check(hepsi.Count >= 7 && sizinti.Count == 0, "rapor: gönderilen hiçbir raporda açık numara ya da e-posta yok", $"{hepsi.Count} rapor, sızıntı {sizinti.Count}");

            // 8) Ayar kapalıyken hiçbir şey gitmez.
            Raporlayici.Ayar.SendReports = false;
            var once = sunucu.Istekler.Count;
            Log.Write("başka bir ayar okunamadı");
            await Raporlayici.IsleAsync();
            await Task.Delay(700);
            r.Check(sunucu.Istekler.Count == once, "rapor: 'Hata raporlarını otomatik gönder' kapalıyken hiçbir istek gitmedi");
        }
        finally
        {
            Raporlayici.Durdur();
            Raporlayici.Ayar = eskiAyar;
        }
    }
}
