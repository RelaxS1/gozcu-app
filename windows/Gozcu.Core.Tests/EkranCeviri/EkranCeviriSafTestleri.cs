using EkranCeviri.Testler;
using Xunit;
using Xunit.Abstractions;

namespace Gozcu.Core.Tests;

/// <summary>
/// Ekran Çeviri'nin saf testleri (EkranCeviri deposunda Testler/Saf koşucusuyla koşan küme) Gözcü'nün çekirdek
/// testlerinde. TEST İNVARİANTI korunur: ÜRETİM dosyaları (windows/Gozcu.Ceviri, WPF/Windows API'sine dokunmayanlar)
/// csproj'da doğrudan derlenir, kopyası değil. Her grup ayrı bir xunit testi; ayrıntılı çıktı test günlüğüne düşer,
/// kalan testlerin adları hata iletisinde görünür. En az sayı kapısı "hiçbir şey koşmadı ama yeşil" durumunu yakalar.
/// </summary>
public sealed class EkranCeviriSafTestleri(ITestOutputHelper cikti)
{
    /// <summary>Gruplar ortak sayaç ve statik yollar (arıza/teşhis günlüğü dizini) kullanır: aynı anda koşmasınlar.</summary>
    static readonly object Kilit = new();

    void Kos(string ad, Action grup, int enAz)
    {
        lock (Kilit)
        {
            var yazici = new StringWriter();
            SafYardimci.Cikti = yazici;
            SafYardimci.Sifirla();
            try { grup(); }
            finally { SafYardimci.Cikti = Console.Out; }
            var gecen = SafYardimci.Gecen;
            var kalan = SafYardimci.Kalanlar.ToList();
            cikti.WriteLine(yazici.ToString());
            cikti.WriteLine($"{ad}: {gecen} geçti, {kalan.Count} kaldı");
            Console.WriteLine($"Ekran Çeviri saf testleri · {ad}: {gecen} geçti, {kalan.Count} kaldı");
            Assert.True(kalan.Count == 0, $"{ad}: {kalan.Count} test kaldı:\n" + string.Join("\n", kalan));
            Assert.True(gecen >= enAz, $"{ad}: yalnız {gecen} test koştu (en az {enAz} bekleniyordu)");
        }
    }

    [Fact] public void GrupA_KaliteLehceDefterler() => Kos("SafTestlerA", SafTestlerA.Kos, 120);
    [Fact] public void GrupB_MotorYanitiOnbellekGecmis() => Kos("SafTestlerB", SafTestlerB.Kos, 40);
    [Fact] public void GrupC_CanliHareketKarari() => Kos("SafTestlerC", SafTestlerC.Kos, 35);
    [Fact] public void GrupD_KisayolDurumBarKonumu() => Kos("SafTestlerD", SafTestlerD.Kos, 20);
}
