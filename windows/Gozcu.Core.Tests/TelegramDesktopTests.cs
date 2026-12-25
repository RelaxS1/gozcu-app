using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

public class TelegramDesktopTests
{
    [Theory]
    [InlineData("\u2068Mia\u2069 – (9999)", "Mia")]
    [InlineData("(3) \u2068Mia Müller\u2069 – (12)", "Mia Müller")]
    [InlineData("Mia", "Mia")]
    [InlineData("Mia (2)", "Mia (2)")]              // parantez adın kendisi
    [InlineData("(3) Mia @ Efe (12)", "Mia")]
    [InlineData("+41 79 000 00 09", "+41 79 000 00 09")]
    public void TitleNamesTheOpenPerson(string title, string name) => Assert.Equal(name, TelegramDesktop.Names(title)[0]);

    [Theory]
    [InlineData("Telegram")]
    [InlineData("Telegram (12)")]
    [InlineData("")]
    public void NoChatNoName(string title) => Assert.Empty(TelegramDesktop.Names(title));

    [Fact] public void NameWithAtSignKeepsBothReadings() =>
        Assert.Equal(new[] { "Shop", "Shop @ Berlin" }, TelegramDesktop.Names("Shop @ Berlin"));

    static ScreenText T(string text, double x, double y) => new(text, x, y, 120, 20);

    [Theory]
    [InlineData("Username")]
    [InlineData("Kullanıcı adı")]
    [InlineData("Benutzername")]
    [InlineData("ayrıca @ikinci_ad, @ucuncu_ad")]
    public void PanelGivesTheUsername(string label) =>
        Assert.Equal(("Mia", "@Mia_Kunde"), TelegramDesktop.FromPanel([T("Mia", 1200, 80), T("+41 79 000 00 09", 1100, 160), T("Mobil", 1100, 182),
            T("@Mia_Kunde", 1100, 210), T(label, 1100, 232)], ["Mia"]));

    [Fact] public void PanelOfAnotherPersonIsIgnored() =>
        Assert.Equal((null, null), TelegramDesktop.FromPanel([T("Leo", 1200, 80), T("@leo_99", 1100, 210), T("Username", 1100, 232)], ["Mia"]));

    [Fact] public void MentionsAreNotThePerson() =>
        Assert.Equal((null, null), TelegramDesktop.FromPanel([T("Mia", 1200, 80), T("@baska_biri", 1100, 210), T("Biyografi", 1100, 232),
            T("@mesajdaki", 700, 300), T("Username", 1100, 322)], ["Mia"]));

    [Fact] public void VisiblePhoneWhenThereIsNoUsername() =>
        Assert.Equal(("Mia", "+41790000009"), TelegramDesktop.FromPanel([T("Mia", 1200, 80), T("+41 79 000 00 09", 1100, 160), T("Mobile", 1100, 182)], ["Mia"]));

    static ScreenText B(string text, double x) => new(text, x, 25, 40, 54);

    [Fact] public void OnlyPeopleHaveTheCallButton()
    {
        Assert.Equal(new TelegramDesktop.TopBar(true, true, 2), TelegramDesktop.ReadTopBar([B("Ara", 1294), B("Mesajları ara", 1334), B("Bilgi", 1374), B("Sohbet menü", 1409)]));
        // EFE'nin dökümündeki sohbet: arama düğmesi yok (grup/kanal).
        Assert.False(TelegramDesktop.ReadTopBar([B("Mesajları ara", 1334), B("Bilgi", 1374), B("Sohbet menü", 1409)]).IsPerson);
        // Dar pencere: "Bilgi" adlı düğme soldaki resimdir, basılmaz.
        Assert.Equal(-1, TelegramDesktop.ReadTopBar([B("Bilgi", 50), B("Ara", 300), B("Sohbet menü", 380)]).InfoButton);
        Assert.False(TelegramDesktop.ReadTopBar([]).ChatOpen);
    }
}
