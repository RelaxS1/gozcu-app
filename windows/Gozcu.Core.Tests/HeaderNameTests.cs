using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

/// <summary>
/// Windows 3.4.0 ve öncesi: Ferdium'da başlığın altındaki "Bugün" / "Dün" gün ayırıcısı ve "Engelle" düğmesi kişi adı
/// sanılıyordu (EFE videosu, 9 Ara 2026). Bunlar asla ad olmamalı; gerçek adlar etkilenmemeli.
/// </summary>
public class HeaderNameTests
{
    [Theory]
    [InlineData("Bugün")]
    [InlineData("BUGÜN")]
    [InlineData("Dün")]
    [InlineData("Çarşamba")]
    [InlineData("Cumartesi")]
    [InlineData("Pazar")]
    [InlineData("Gestern")]
    [InlineData("Samstag")]
    [InlineData("Yesterday")]
    [InlineData("aujourd'hui")]
    [InlineData("12.11.2026")]
    [InlineData("5 Aralık 2026")]
    [InlineData("5. Dezember 2026")]
    [InlineData("December 5, 2026")]
    [InlineData("Engelle")]
    [InlineData("Kişilere ekle")]
    [InlineData("Şikayet et")]
    [InlineData("Blockieren")]
    [InlineData("Zu Kontakten hinzufügen")]
    [InlineData("Add to contacts")]
    [InlineData("1 okunmamış mesaj")]
    [InlineData("3 ungelesene Nachrichten")]
    [InlineData("‎Bugün‎")]
    [InlineData("")]
    public void UiTextIsNotAName(string text) => Assert.True(ChatHeader.NotAName(text));

    [Theory]
    [InlineData("Anna Müller")]
    [InlineData("Hevin")]
    [InlineData("Julian")]
    [InlineData("Bank Ahmet")]
    [InlineData("12 Rosen")]
    [InlineData("Mia 2")]
    [InlineData("Cem Kaya, çevrimiçi")]
    public void RealNamesStay(string text) => Assert.False(ChatHeader.NotAName(text));
}
