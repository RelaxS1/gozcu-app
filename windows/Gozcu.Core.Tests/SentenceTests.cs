using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

/// <summary>Noktalama düzeltici — Mac'teki "Almanca cümle düzeltme" testlerinin aynısı.</summary>
public class SentenceTests
{
    [Theory]
    [InlineData("Ich gehe jetzt.", "Ich gehe jetzt")]
    [InlineData("heute Ich bin da", "Heute ich bin da")]
    [InlineData("ich glaube, dass Ich recht habe", "Ich glaube dass ich recht habe")]
    [InlineData("Das ist gut! ich komme. Du auch?", "Das ist gut Ich komme Du auch")]
    [InlineData("Hallo\nich bin hier", "Hallo\nIch bin hier")]
    [InlineData("Können Sie kommen?", "Können Sie kommen")]
    [InlineData("  wie geht's?", "  Wie gehts")]
    [InlineData("Über Größe, Äpfel und Übung.", "Über größe äpfel und übung")]
    [InlineData("", "")]
    [InlineData("...", "")]
    [InlineData("Hallo\r\nich bin hier", "Hallo\r\nIch bin hier")]
    public void FormatsLikeMac(string input, string expected) => Assert.Equal(expected, GermanSentenceFormatter.Format(input));

    [Theory]
    [InlineData("Ctrl+Alt+N", "Ctrl+Alt+N")]
    [InlineData("ctrl+shift+d", "Ctrl+Shift+D")]
    [InlineData("F8", "F8")]
    [InlineData("Win+Boşluk", "Win+Boşluk")]
    [InlineData("Alt+1", "Alt+1")]
    public void ParsesShortcuts(string text, string display) => Assert.Equal(display, Shortcut.Parse(text)?.ToString());

    [Theory]
    [InlineData("N")]
    [InlineData("Shift+N")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+N+M")]
    [InlineData("Ctrl+Esc")]
    [InlineData("")]
    public void RejectsBadShortcuts(string text) => Assert.Null(Shortcut.Parse(text));

    [Theory]
    [InlineData("Ctrl+V")]
    [InlineData("Ctrl+C")]
    [InlineData("ctrl+x")]
    [InlineData("Ctrl+A")]
    [InlineData("Ctrl+Z")]
    [InlineData("Ctrl+Y")]
    [InlineData("Alt+F4")]
    public void RejectsReservedShortcuts(string text)
    {
        // Genel kısayol olursa her uygulamada kopyala/yapıştır bozulur ve Gözcü'nün kendi Ctrl+C / Ctrl+V'si onu tetikler.
        Assert.Null(Shortcut.Parse(text));
        var parts = text.Split('+');
        var key = parts[^1].ToUpperInvariant();
        var shortcut = new Shortcut(text.Contains("trl", StringComparison.OrdinalIgnoreCase), text.StartsWith("Alt", StringComparison.OrdinalIgnoreCase), false, false,
            key.StartsWith('F') && key.Length > 1 ? 0x6F + int.Parse(key[1..]) : key[0]);
        Assert.False(shortcut.IsValid);
        Assert.NotNull(shortcut.Reserved);
    }

    [Theory]
    [InlineData("Ctrl+Shift+V", "Ctrl+Shift+V")]
    [InlineData("Ctrl+Alt+C", "Ctrl+Alt+C")]
    [InlineData("Alt+F5", "Alt+F5")]
    public void KeepsNearbyShortcuts(string text, string display) => Assert.Equal(display, Shortcut.Parse(text)?.ToString());

    [Fact] public void DefaultIsCtrlAltN()
    {
        Assert.Equal("Ctrl+Alt+N", Shortcut.Default.ToString());
        Assert.Equal(3u, Shortcut.Default.Modifiers);
    }
}
