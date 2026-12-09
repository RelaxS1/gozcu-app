using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

/// <summary>Hata raporlarının saf kuralları (raporlar/PROTOKOL.md): kişisel veri gitmez, sınırlar tutar.</summary>
public class RaporTests
{
    [Theory]
    [InlineData("başlık +41 79 845 79 55 okundu", "başlık …55 okundu")]
    [InlineData("numara +41798457955", "numara …55")]
    [InlineData("(0532) 123-45-67 aradı", "…67 aradı")]
    [InlineData("kişi 0090 505 991 58 41", "kişi …41")]
    [InlineData("liste …53 · 25 ms · 12345", "liste …53 · 25 ms · 12345")]
    [InlineData("hesap Mia: 3 sayfa", "hesap Mia: 3 sayfa")]
    public void NumaralarMaskelenir(string girdi, string beklenen) => Assert.Equal(beklenen, RaporMetni.Maskele(girdi));

    [Fact]
    public void SaatVeTarihKorunur()
    {
        Assert.Equal("2026-12-09 10:42:01 Gözcü başladı 3.4.0", RaporMetni.Maskele("2026-12-09 10:42:01 Gözcü başladı 3.4.0"));
        Assert.Equal("07:38:32 · 575 ms · numara …53", RaporMetni.Maskele("07:38:32 · 575 ms · numara +41 79 845 79 53"));
    }

    [Fact]
    public void EpostaMaskelenir() => Assert.Equal("giriş e-posta tamam", RaporMetni.Maskele("giriş ali.veli+x@ornek.com.tr tamam"));

    [Theory]
    [InlineData("başlık okunamadı: COMException", true)]
    [InlineData("ayarlar yazılamadı: IOException", true)]
    [InlineData("erişim: indirme hatası: zaman aşımı", true)]
    [InlineData("erişim tt: başarısız — bağlantı yok", true)]
    [InlineData("erişim: tt yetmedi — 2/5", true)]
    [InlineData("beklenmeyen hata: System.NullReferenceException", true)]
    [InlineData("noktalama: kayıtlı kısayol kullanılamıyor (Ctrl+V)", true)]
    [InlineData("Gözcü başladı 3.4.0", false)]
    [InlineData("Payda girişi yapıldı", false)]
    [InlineData("hatırlatma bildirildi", false)]
    [InlineData("rapor: kuyruk 0", false)]
    [InlineData("ses üretildi (1200 bayt, 40 karakter)", false)]
    public void HataSatiriTanınır(string satir, bool hata) => Assert.Equal(hata, RaporMetni.HataSatiri(satir));

    [Fact]
    public void ImzaRakamlariVeYollariSoyutlar()
    {
        var a = RaporMetni.Imza("erişim", @"C:\Users\ali\AppData\x.dll kopyalanamadı (hata 5)");
        var b = RaporMetni.Imza("erişim", @"C:\Users\veli\AppData\y.dll kopyalanamadı (hata 32)");
        Assert.Equal(a, b);
        Assert.Equal("erişim/<yol> kopyalanamadı (hata #)", a);
        Assert.True(RaporMetni.Imza("x", new string('a', 500)).Length <= RaporMetni.ImzaSiniri);
    }

    [Fact]
    public void SatirAlanaAyrilir()
    {
        Assert.Equal(("erişim", "indirme hatası: x"), RaporMetni.Ayir("erişim: indirme hatası: x"));
        Assert.Equal("beklenmeyen", RaporMetni.Ayir("beklenmeyen bir şey oldu").Alan);
    }

    [Fact]
    public void KirpmaYonleri()
    {
        Assert.Equal("abc", RaporMetni.Bas("abcdef", 3));
        Assert.Equal("…ef", RaporMetni.Son("abcdef", 3));
        Assert.Equal("abc", RaporMetni.Son("abc", 3));
    }

    [Fact]
    public void KimlikKurallaraUyar()
    {
        var id = RaporMetni.Kimlik("3f2a9c1e-77aa-4b0c-9d1e-123456789abc", 1796803339825, new Random(1));
        Assert.Matches("^[A-Za-z0-9-]+$", id);
        Assert.True(id.Length <= 40);
        Assert.StartsWith("3f2a9c1e-1796803339825-", id);
    }

    [Theory]
    [InlineData(200, true)] [InlineData(204, true)] [InlineData(400, true)] [InlineData(401, true)] [InlineData(403, true)]
    [InlineData(500, false)] [InlineData(503, false)] [InlineData(429, false)] [InlineData(null, false)]
    public void KuyrukKarari(int? durum, bool sil) => Assert.Equal(sil, RaporMetni.KuyruktanSil(durum));

    [Fact]
    public void HataAyniImzaAltiSaatteBir()
    {
        var s = new RaporSiniri();
        var t = new DateTime(2026, 12, 9, 10, 0, 0);
        Assert.Equal((true, 1), s.Izin(RaporTuru.Hata, "a/b", t));
        Assert.Equal((false, 1), s.Izin(RaporTuru.Hata, "a/b", t.AddMinutes(5)));
        Assert.Equal((false, 2), s.Izin(RaporTuru.Hata, "a/b", t.AddHours(1)));
        Assert.True(s.Izin(RaporTuru.Hata, "a/c", t.AddHours(1)).Gonder);   // başka imza ayrı sayılır
        Assert.Equal((true, 3), s.Izin(RaporTuru.Hata, "a/b", t.AddHours(6).AddMinutes(1)));   // arada görülen 2 tekrar + bu
    }

    [Fact]
    public void EksikSaatteBir()
    {
        var s = new RaporSiniri();
        var t = new DateTime(2026, 12, 9, 10, 0, 0);
        Assert.True(s.Izin(RaporTuru.Eksik, "payda-okuma/baslik-yok", t).Gonder);
        Assert.False(s.Izin(RaporTuru.Eksik, "payda-okuma/baslik-yok", t.AddMinutes(59)).Gonder);
        Assert.True(s.Izin(RaporTuru.Eksik, "payda-okuma/baslik-yok", t.AddMinutes(61)).Gonder);
    }

    [Fact]
    public void GunlukSinirlar()
    {
        var s = new RaporSiniri();
        var t = new DateTime(2026, 12, 9, 1, 0, 0);
        for (var i = 0; i < 10; i++) Assert.True(s.Izin(RaporTuru.Cokme, "c/" + i, t).Gonder);
        Assert.False(s.Izin(RaporTuru.Cokme, "c/x", t).Gonder);
        for (var i = 0; i < 50; i++) Assert.True(s.Izin(RaporTuru.Nabiz, "n", t).Gonder);
        Assert.False(s.Izin(RaporTuru.Tani, "t", t).Gonder);   // toplam 60
        Assert.True(s.Izin(RaporTuru.Tani, "t", t.AddDays(1)).Gonder);   // ertesi gün sıfırlanır
    }

    [Fact]
    public void BekleyenlerNabizaGider()
    {
        var s = new RaporSiniri();
        var t = new DateTime(2026, 12, 9, 10, 0, 0);
        s.Izin(RaporTuru.Hata, "a/b", t);
        s.Izin(RaporTuru.Hata, "a/b", t.AddMinutes(1));
        s.Izin(RaporTuru.Hata, "a/b", t.AddMinutes(2));
        var bekleyen = s.BekleyenleriAl();
        Assert.Equal(2, bekleyen["hata|a/b"]);
        Assert.Empty(s.BekleyenleriAl());
    }
}
