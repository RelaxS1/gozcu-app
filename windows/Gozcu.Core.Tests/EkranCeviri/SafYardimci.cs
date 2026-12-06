namespace EkranCeviri.Testler;

/// <summary>
/// Saf test koşucusunun ortak sayacı ve çıktı biçimi (EkranCeviri deposundaki
/// Testler/SafYardimci.cs). Gözcü'de bu testler xunit içinden koşar
/// (<c>EkranCeviriSafTestleri</c>): çıktı <see cref="Cikti"/>'ya yazılır, kalan
/// testlerin adları <see cref="Kalanlar"/>'da toplanır ve xunit bunlarla düşer.
/// </summary>
public static class SafYardimci
{
    private static int _gecen;
    private static readonly List<string> _kalanlar = [];

    /// <summary>Çıktı yazıcısı (varsayılan konsol; xunit testi kendi yazıcısını verir).</summary>
    public static TextWriter Cikti { get; set; } = Console.Out;

    public static int Gecen => _gecen;
    public static IReadOnlyList<string> Kalanlar => _kalanlar;

    public static void Baslik(string s) => Cikti.WriteLine($"\n{s}:");

    public static void Dogru(bool kosul, string ad)
    {
        if (kosul) { _gecen++; Cikti.WriteLine($"  ✓ {ad}"); }
        else { _kalanlar.Add(ad); Cikti.WriteLine($"  ✗ {ad}"); }
    }

    public static void Esit<T>(T beklenen, T gelen, string ad)
    {
        if (EqualityComparer<T>.Default.Equals(beklenen, gelen))
        {
            _gecen++;
            Cikti.WriteLine($"  ✓ {ad}");
        }
        else
        {
            _kalanlar.Add($"{ad} — beklenen: \"{beklenen}\", gelen: \"{gelen}\"");
            Cikti.WriteLine($"  ✗ {ad}\n      beklenen: \"{beklenen}\""
                          + $"\n      gelen   : \"{gelen}\"");
        }
    }

    public static void Sifirla() { _gecen = 0; _kalanlar.Clear(); }

    /// <summary>Özet satırı ve çıkış kodu (0 = hepsi geçti).</summary>
    public static int Bitir(string etiket)
    {
        Cikti.WriteLine();
        var ad = string.IsNullOrEmpty(etiket) ? "TÜM TESTLER" : $"TÜM {etiket} TESTLER";
        if (_kalanlar.Count == 0)
        {
            Cikti.WriteLine($"{ad} GEÇTİ ✅  ({_gecen} test)");
            return 0;
        }
        Cikti.WriteLine($"BAŞARISIZ ❌  {_kalanlar.Count} test kaldı, {_gecen} geçti");
        return 1;
    }
}
