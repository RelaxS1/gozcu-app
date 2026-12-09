using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Gozcu.Core;

/// <summary>Rapor türleri (raporlar/PROTOKOL.md). Sunucuya küçük harf adlarıyla gider.</summary>
public enum RaporTuru { Cokme, Hata, Eksik, Nabiz, Tani }

/// <summary>
/// Hata raporlarının saf (ağsız, Windows'suz) kuralları: maskeleme, imza, hata satırı tanıma, kırpma, kimlik.
/// Mac'teki GozcuCore ile aynı kurallar; kişisel veri sunucuya hiç gitmez.
/// </summary>
public static class RaporMetni
{
    public const int OzetSiniri = 500, ImzaSiniri = 200, IzSiniri = 90_000, EkSiniri = 25_000;

    public static string Ad(RaporTuru tur) => tur switch
    {
        RaporTuru.Cokme => "cokme", RaporTuru.Hata => "hata", RaporTuru.Eksik => "eksik", RaporTuru.Nabiz => "nabiz", _ => "tani",
    };

    // Günlük saatleri ve tarihleri numara sanılmasın: önce saklanır, maskelemeden sonra geri konur.
    static readonly Regex Tarih = new(@"\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2}(?::\d{2})?(?:\.\d+)?)?|\b\d{1,2}:\d{2}(?::\d{2})?\b", RegexOptions.Compiled);
    // Rakam grupları arasında en çok İKİ ayraç (boşluk, -, (, ), .): "+41 79 845 79 55", "(0532) 123-45-67".
    static readonly Regex Rakamlar = new(@"\+?\(?\d(?:[ \-().]{0,2}\d)+", RegexOptions.Compiled);
    static readonly Regex Eposta = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

    /// <summary>6 ve daha çok rakamlı dizi → "…" + son 2 rakam; e-posta → "e-posta". Saat/tarih korunur.</summary>
    public static string Maskele(string? metin)
    {
        if (string.IsNullOrEmpty(metin)) return "";
        var saklanan = new List<string>();
        var ara = Tarih.Replace(metin, m => { saklanan.Add(m.Value); return $"\u0001{saklanan.Count - 1}\u0002"; });
        ara = Eposta.Replace(ara, "e-posta");
        ara = Rakamlar.Replace(ara, m =>
        {
            var rakam = m.Value.Where(char.IsDigit).ToArray();
            return rakam.Length >= 6 ? "…" + new string(rakam[^2..]) : m.Value;
        });
        return Regex.Replace(ara, "\u0001(\\d+)\u0002", m => saklanan[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)]);
    }

    static readonly Regex Olumsuz = new(@"\w+(?:amadı|emedi|amıyor|emiyor|amaz|emez)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly string[] HataSozcukleri = ["hata", "başarısız", "yetmedi", "beklenmeyen", "exception", "çöktü", "zaman aşımı"];
    static readonly string[] Olagan = ["hata yok", "hatasız", "hata raporu", "rapor:"];

    /// <summary>Günlük satırı bir hata/aksaklık mı (okunamadı, yazılamadı, başarısız, beklenmeyen hata…)?</summary>
    public static bool HataSatiri(string? satir)
    {
        if (string.IsNullOrWhiteSpace(satir)) return false;
        var kucuk = satir.ToLower(new CultureInfo("tr-TR"));
        if (Olagan.Any(kucuk.Contains)) return false;
        return HataSozcukleri.Any(kucuk.Contains) || Olumsuz.IsMatch(kucuk);
    }

    /// <summary>Gruplama anahtarı: "alan/ileti", rakamlar '#', yollar kısaltılmış, en çok 200 karakter.</summary>
    public static string Imza(string alan, string ileti)
    {
        var temiz = Regex.Replace(Maskele(ileti), @"[A-Za-z]:\\[^\s:]+|/(?:Users|home|private|tmp)/[^\s:]+", "<yol>");
        temiz = Regex.Replace(temiz, @"\d+", "#");
        temiz = Regex.Replace(temiz, @"\s+", " ").Trim();
        var imza = $"{alan.Trim()}/{temiz}";
        return imza.Length <= ImzaSiniri ? imza : imza[..ImzaSiniri];
    }

    /// <summary>Günlük satırından alan ve ileti: "erişim: indirme hatası: …" → ("erişim", "indirme hatası: …").</summary>
    public static (string Alan, string Ileti) Ayir(string satir)
    {
        var i = satir.IndexOf(':');
        if (i > 0 && i <= 40) return (satir[..i].Trim(), satir[(i + 1)..].Trim());
        var sozler = satir.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        return (sozler.Length > 0 ? sozler[0] : "genel", satir.Trim());
    }

    /// <summary>Baştan kırpar (özet, ek).</summary>
    public static string Bas(string? metin, int sinir) => metin is null ? "" : metin.Length <= sinir ? metin : metin[..sinir];

    /// <summary>Sondan kırpar (iz: en yeni olaylar kalsın).</summary>
    public static string Son(string? metin, int sinir) => metin is null ? "" : metin.Length <= sinir ? metin : "…" + metin[^(sinir - 1)..];

    /// <summary>Rapor kimliği: "{kurulumun ilk 8'i}-{unix ms}-{rastgele 4}" (≤ 40, [A-Za-z0-9-]).</summary>
    public static string Kimlik(string kurulum, long unixMs, Random rastgele)
    {
        var bas = new string(kurulum.Where(char.IsAsciiLetterOrDigit).Take(8).ToArray());
        var son = new StringBuilder();
        const string harfler = "abcdefghijklmnopqrstuvwxyz0123456789";
        for (var i = 0; i < 4; i++) son.Append(harfler[rastgele.Next(harfler.Length)]);
        return $"{(bas.Length > 0 ? bas : "gozcu")}-{unixMs}-{son}";
    }

    /// <summary>Kuyruktaki rapor ne olsun: 2xx gitti, 400/401/403 kural reddi ya da zaten var (atılır), diğerleri yeniden denenir.</summary>
    public static bool KuyruktanSil(int? durum) => durum is >= 200 and < 300 or 400 or 401 or 403;
}

/// <summary>
/// Rapor sınırları (kuruluma göre): hata aynı imza 6 saatte 1, eksik aynı imza 1 saatte 1, çökme günde 10, toplam günde 60.
/// Arada görülen tekrarlar sayılır ve bir sonraki rapora (ya da nabıza) "sayi" olarak eklenir. Durum diske yazılabilir.
/// </summary>
public sealed class RaporSiniri
{
    public Dictionary<string, DateTime> SonGonderim { get; set; } = new();
    public Dictionary<string, int> Bekleyen { get; set; } = new();
    public string Gun { get; set; } = "";
    public Dictionary<string, int> GunlukSayi { get; set; } = new();

    public const int GunlukToplam = 60, GunlukCokme = 10;

    static TimeSpan Aralik(RaporTuru tur) => tur switch
    {
        RaporTuru.Hata => TimeSpan.FromHours(6),
        RaporTuru.Eksik => TimeSpan.FromHours(1),
        _ => TimeSpan.Zero,
    };

    /// <summary>Gönderilsin mi? Evet ise kaç kez görüldüğü (bu dahil) döner; hayır ise tekrar sayılır.</summary>
    public (bool Gonder, int Sayi) Izin(RaporTuru tur, string imza, DateTime simdi)
    {
        var gun = simdi.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (gun != Gun) { Gun = gun; GunlukSayi.Clear(); }
        var anahtar = RaporMetni.Ad(tur) + "|" + imza;
        Bekleyen.TryGetValue(anahtar, out var onceki);
        var aralik = Aralik(tur);
        var erken = aralik > TimeSpan.Zero && SonGonderim.TryGetValue(anahtar, out var son) && simdi - son < aralik;
        var toplam = GunlukSayi.GetValueOrDefault("toplam");
        var cokme = GunlukSayi.GetValueOrDefault("cokme");
        if (erken || toplam >= GunlukToplam || (tur == RaporTuru.Cokme && cokme >= GunlukCokme))
        {
            Bekleyen[anahtar] = onceki + 1;
            Temizle(simdi);
            return (false, onceki + 1);
        }
        SonGonderim[anahtar] = simdi;
        Bekleyen.Remove(anahtar);
        GunlukSayi["toplam"] = toplam + 1;
        if (tur == RaporTuru.Cokme) GunlukSayi["cokme"] = cokme + 1;
        Temizle(simdi);
        return (true, onceki + 1);
    }

    /// <summary>Nabız için: gönderilemeyip sayılan tekrarlar (imza → adet); okununca sıfırlanır.</summary>
    public Dictionary<string, int> BekleyenleriAl()
    {
        var kopya = new Dictionary<string, int>(Bekleyen);
        Bekleyen.Clear();
        return kopya;
    }

    // Bir günden eski gönderim kayıtları tutulmaz (dosya büyümesin).
    void Temizle(DateTime simdi)
    {
        if (SonGonderim.Count < 200) return;
        foreach (var k in SonGonderim.Where(p => simdi - p.Value > TimeSpan.FromDays(1)).Select(p => p.Key).ToList()) SonGonderim.Remove(k);
    }
}
