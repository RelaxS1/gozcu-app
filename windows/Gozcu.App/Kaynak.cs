using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Gozcu.App;

/// <summary>
/// Makinenin kaynak durumu, kullanıcı görmeden: sistem işlemcisi, bellek, Gözcü'nün kendi payı ve en çok işlemci kullanan
/// uygulamalar (süreç adına göre toplanmış; msedgewebview2 sahibine yazılır). 30 sn'de bir TEK çekirdek çağrısıyla
/// (NtQuerySystemInformation) ölçülür, son 10 dk tutulur. Yalnız süreç adları gider — pencere başlığı, içerik yok.
/// "Fan çok çalışıyor" denince kaynağı nabızda, tanı yanıtında ve kendiliğinden gelen "kaynak/…" eksik raporunda görülür.
/// </summary>
public static class Kaynak
{
    public sealed record Grup(string Ad, double Cpu, double Mb, int Adet);

    /// <param name="Sistem">tüm makinenin işlemci yüzdesi</param>
    /// <param name="Gozcu">Gözcü'nün makine içindeki işlemci yüzdesi</param>
    public sealed record Aralik(DateTime Zaman, double Saniye, double Sistem, double Gozcu, double GozcuMb, int BellekYuzde, double BosGb, List<Grup> Gruplar);

    sealed record Surec(int Pid, int Ebeveyn, string Ad, long Cpu, long OzelBayt, long Olusma);

    const int Tut = 20;
    static readonly object kilit = new();
    static readonly List<Aralik> son = [];
    static Dictionary<(int, long), Surec>? onceki;
    static long oncekiAn;
    static (long Bos, long Cekirdek, long Kullanici) oncekiSistem;
    static Timer? zamanlayici;
    static readonly Dictionary<string, DateTime> sonUyari = [];

    public static int Cekirdek => Environment.ProcessorCount;

    public static void Baslat()
    {
        lock (kilit) zamanlayici ??= new Timer(_ => Tur(), null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));
    }

    public static void Durdur()
    {
        lock (kilit)
        {
            zamanlayici?.Dispose();
            zamanlayici = null;
            son.Clear();
            onceki = null;
        }
    }

    static void Tur()
    {
        try
        {
            if (Olc() is not { } a) return;
            List<Aralik> pencere;
            lock (kilit)
            {
                son.Add(a);
                if (son.Count > Tut) son.RemoveAt(0);
                pencere = [.. son];
            }
            foreach (var (imza, ozet) in Degerlendir(pencere, Cekirdek))
            {
                lock (kilit)
                {
                    if (sonUyari.TryGetValue(imza, out var t) && DateTime.Now - t < TimeSpan.FromHours(1)) continue;
                    sonUyari[imza] = DateTime.Now;
                }
                Raporlayici.Eksik(imza, ozet, () => new JsonObject { ["kaynak"] = Ozet(pencere) });
            }
        }
        catch (Exception e) { Log.Write("kaynak ölçümü: " + e.GetType().Name); }
    }

    /// <summary>Önceki ölçümden bu yana geçen aralık (ilk çağrıda null).</summary>
    static Aralik? Olc()
    {
        var simdi = Surecler();
        var an = Stopwatch.GetTimestamp();
        GetSystemTimes(out var bos, out var cekirdek, out var kullanici);
        var bellek = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref bellek);
        Dictionary<(int, long), Surec>? eski;
        long eskiAn;
        (long Bos, long Cekirdek, long Kullanici) eskiSistem;
        lock (kilit)
        {
            (eski, eskiAn, eskiSistem) = (onceki, oncekiAn, oncekiSistem);
            (onceki, oncekiAn, oncekiSistem) = (simdi, an, (bos, cekirdek, kullanici));
        }
        if (eski is null) return null;
        var saniye = Stopwatch.GetElapsedTime(eskiAn, an).TotalSeconds;
        if (saniye < 0.2) return null;
        var toplamMesgul = (cekirdek - eskiSistem.Cekirdek) + (kullanici - eskiSistem.Kullanici);
        var sistem = toplamMesgul > 0 ? Math.Clamp(100.0 * (toplamMesgul - (bos - eskiSistem.Bos)) / toplamMesgul, 0, 100) : 0;
        var kapasite = saniye * 1e7 * Cekirdek;   // 100 ns birimiyle tüm çekirdekler
        var pidler = simdi.Values.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First());
        var gruplar = new Dictionary<string, (long Cpu, long Bayt, int Adet)>(StringComparer.OrdinalIgnoreCase);
        var benim = Environment.ProcessId;
        double gozcu = 0, gozcuMb = 0;
        foreach (var (anahtar, p) in simdi)
        {
            if (p.Pid == 0) continue;
            var fark = eski.TryGetValue(anahtar, out var o) ? p.Cpu - o.Cpu : p.Cpu;   // yeni süreç: doğduğundan beri
            if (fark < 0) fark = 0;
            if (p.Pid == benim)
            {
                gozcu = 100.0 * fark / kapasite;
                gozcuMb = p.OzelBayt / 1048576.0;
            }
            var ad = p.Pid == benim ? "Gözcü" : GrupAdi(p, pidler);
            var g = gruplar.TryGetValue(ad, out var v) ? v : default;
            gruplar[ad] = (g.Cpu + fark, g.Bayt + p.OzelBayt, g.Adet + 1);
        }
        var liste = gruplar.Select(kv => new Grup(kv.Key, Math.Round(100.0 * kv.Value.Cpu / kapasite, 1), Math.Round(kv.Value.Bayt / 1048576.0), kv.Value.Adet))
            .OrderByDescending(x => x.Cpu).ThenByDescending(x => x.Mb).ToList();
        return new Aralik(DateTime.Now, saniye, Math.Round(sistem, 1), Math.Round(gozcu, 2), Math.Round(gozcuMb), (int)bellek.dwMemoryLoad,
            Math.Round(bellek.ullAvailPhys / 1073741824.0, 1), liste);
    }

    /// <summary>Elektron/Chromium uygulamaları onlarca süreç açar: ada göre toplanır. WebView2 süreçleri sahibine yazılır.</summary>
    static string GrupAdi(Surec p, Dictionary<int, Surec> pidler)
    {
        var ad = Sade(p.Ad);
        if (!ad.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) return ad;
        var simdiki = p;
        for (var i = 0; i < 6; i++)
        {
            // Ebeveyn kimliği yeniden kullanılmış olabilir: ebeveyn çocuktan önce doğmuş olmalı.
            if (!pidler.TryGetValue(simdiki.Ebeveyn, out var ebeveyn) || ebeveyn.Olusma > simdiki.Olusma) break;
            var ebeveynAdi = Sade(ebeveyn.Ad);
            if (!ebeveynAdi.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) return $"WebView2 ({ebeveynAdi})";
            simdiki = ebeveyn;
        }
        return "WebView2";
    }

    static string Sade(string ad) => ad.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? ad[..^4] : ad;

    /// <summary>Sınama ve tanı: şimdi, verilen süre boyunca ölçer (zamanlayıcıyı bozmadan).</summary>
    public static Aralik? AnlikOlc(TimeSpan sure)
    {
        lock (kilit)
        {
            var kayit = (onceki, oncekiAn, oncekiSistem);
            try
            {
                onceki = null;
                Olc();
                Thread.Sleep(sure);
                return Olc();
            }
            finally { (onceki, oncekiAn, oncekiSistem) = kayit; }
        }
    }

    /// <summary>Kendiliğinden gönderilecek uyarılar: işlemci 5 dk boyunca yüksek, ya da Gözcü'nün kendisi ağır.</summary>
    public static List<(string Imza, string Ozet)> Degerlendir(IReadOnlyList<Aralik> pencere, int cekirdek)
    {
        var sonuc = new List<(string, string)>();
        var bes = pencere.Skip(Math.Max(0, pencere.Count - 10)).ToList();
        if (bes.Count < 10 || bes.Sum(a => a.Saniye) < 240) return sonuc;
        var sistem = bes.Average(a => a.Sistem);
        var gozcu = bes.Average(a => a.Gozcu);
        var enCok = string.Join(", ", Topla(bes).Where(g => g.Ad != "Gözcü").Take(3).Select(g => $"{g.Ad}{(g.Adet > 1 ? $" ×{g.Adet}" : "")} %{g.Cpu:0}"));
        if (sistem >= 80)
            sonuc.Add(("kaynak/islemci-yuksek", $"işlemci 5 dk ort. %{sistem:0} · en çok: {enCok} · Gözcü %{gozcu:0.0}"));
        var tekCekirdek = gozcu * cekirdek;
        if (tekCekirdek >= 25 || bes[^1].GozcuMb >= 700)
            sonuc.Add(("kaynak/gozcu-yuk", $"Gözcü 5 dk ort. tek çekirdeğin %{tekCekirdek:0}'i, {bes[^1].GozcuMb:0} MB · makine %{sistem:0} · en çok: {enCok}"));
        return sonuc;
    }

    /// <summary>Aralıkların ortalaması: grup başına işlemci (makinenin yüzdesi), son bellek ve süreç sayısı.</summary>
    static List<Grup> Topla(IReadOnlyList<Aralik> pencere)
    {
        var toplam = pencere.Sum(a => a.Saniye);
        if (toplam <= 0) return [];
        var sonAralik = pencere[^1].Gruplar.ToDictionary(g => g.Ad, StringComparer.OrdinalIgnoreCase);
        return pencere.SelectMany(a => a.Gruplar.Select(g => (g.Ad, Agirlik: g.Cpu * a.Saniye)))
            .GroupBy(x => x.Ad, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Grup(g.Key, Math.Round(g.Sum(x => x.Agirlik) / toplam, 1),
                sonAralik.TryGetValue(g.Key, out var s) ? s.Mb : 0, sonAralik.TryGetValue(g.Key, out var s2) ? s2.Adet : 0))
            .OrderByDescending(x => x.Cpu).ThenByDescending(x => x.Mb).ToList();
    }

    /// <summary>Rapor eki. anlik verilirse en başta o ölçüm de yer alır (tanı isteği: "şu an").</summary>
    public static JsonObject Ozet(IReadOnlyList<Aralik>? pencere = null, Aralik? anlik = null)
    {
        if (pencere is null) lock (kilit) pencere = [.. son];
        var ek = new JsonObject
        {
            ["cekirdek"] = Cekirdek,
            ["toplamBellekGb"] = ToplamBellekGb(),
        };
        if (anlik is { } a) ek["simdi"] = AralikJson(a, a.Gruplar, 10);
        if (pencere.Count > 0)
        {
            var dk = pencere.Sum(x => x.Saniye) / 60;
            var ort = new JsonObject
            {
                ["dakika"] = Math.Round(dk, 1),
                ["sistemOrt"] = Math.Round(pencere.Average(x => x.Sistem), 1),
                ["sistemEnCok"] = pencere.Max(x => x.Sistem),
                ["gozcuOrt"] = Math.Round(pencere.Average(x => x.Gozcu), 2),
                ["gozcuTekCekirdek"] = Math.Round(pencere.Average(x => x.Gozcu) * Cekirdek, 1),
                ["gozcuMb"] = pencere[^1].GozcuMb,
                ["bellekYuzde"] = pencere[^1].BellekYuzde,
                ["bosGb"] = pencere[^1].BosGb,
                ["enCok"] = GrupJson(Topla(pencere), 10),
            };
            ek["sonDakikalar"] = ort;
        }
        return ek;
    }

    static JsonObject AralikJson(Aralik a, List<Grup> gruplar, int kac) => new()
    {
        ["saniye"] = Math.Round(a.Saniye, 1),
        ["sistem"] = a.Sistem,
        ["gozcu"] = a.Gozcu,
        ["gozcuTekCekirdek"] = Math.Round(a.Gozcu * Cekirdek, 1),
        ["gozcuMb"] = a.GozcuMb,
        ["bellekYuzde"] = a.BellekYuzde,
        ["bosGb"] = a.BosGb,
        ["enCok"] = GrupJson(gruplar, kac),
    };

    static JsonArray GrupJson(List<Grup> gruplar, int kac)
    {
        var dizi = new JsonArray();
        var secilen = gruplar.Take(kac).ToList();
        // Bellekte en büyükler de görünsün (işlemcide sessiz ama belleği dolduran uygulama).
        foreach (var g in gruplar.OrderByDescending(x => x.Mb).Take(3)) if (!secilen.Contains(g)) secilen.Add(g);
        if (gruplar.FirstOrDefault(x => x.Ad == "Gözcü") is { } benim && !secilen.Contains(benim)) secilen.Add(benim);
        foreach (var g in secilen)
            dizi.Add(new JsonObject { ["ad"] = g.Ad, ["cpu"] = g.Cpu, ["mb"] = g.Mb, ["adet"] = g.Adet });
        return dizi;
    }

    static double ToplamBellekGb()
    {
        var bellek = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref bellek) ? Math.Round(bellek.ullTotalPhys / 1073741824.0, 1) : 0;
    }

    // ---------- Süreç listesi: tek çağrı, süreç açmadan (korumalı süreçler dahil) ----------

    static Dictionary<(int, long), Surec> Surecler()
    {
        var liste = new Dictionary<(int, long), Surec>();
        if (IntPtr.Size != 8) return liste;   // alan yerleşimi 64 bit içindir (Gözcü x64/arm64 yayımlanır)
        var boyut = 1 << 20;
        for (var deneme = 0; deneme < 6; deneme++)
        {
            var tampon = Marshal.AllocHGlobal(boyut);
            try
            {
                var durum = NtQuerySystemInformation(5, tampon, boyut, out var gereken);
                if (durum == unchecked((int)0xC0000004)) { boyut = Math.Max(boyut * 2, gereken + 65536); continue; }
                if (durum != 0) throw new InvalidOperationException($"NtQuerySystemInformation 0x{durum:X8}");
                var yer = 0;
                while (true)
                {
                    var p = tampon + yer;
                    var sonraki = Marshal.ReadInt32(p, 0);
                    var olusma = Marshal.ReadInt64(p, 32);
                    var cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    var adUzunluk = (ushort)Marshal.ReadInt16(p, 56);
                    var adYeri = Marshal.ReadIntPtr(p, 64);
                    var pid = (int)Marshal.ReadIntPtr(p, 80);
                    var ebeveyn = (int)Marshal.ReadIntPtr(p, 88);
                    var ozel = Marshal.ReadInt64(p, 8);   // WorkingSetPrivateSize: Görev Yöneticisi'nin "Bellek" sütunu
                    var ad = pid == 0 ? "Idle" : adYeri == IntPtr.Zero ? "System" : Marshal.PtrToStringUni(adYeri, adUzunluk / 2) ?? "?";
                    liste[(pid, olusma)] = new Surec(pid, ebeveyn, ad, cpu, ozel, olusma);
                    if (sonraki <= 0) break;
                    yer += sonraki;
                }
                return liste;
            }
            finally { Marshal.FreeHGlobal(tampon); }
        }
        return liste;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);
}
