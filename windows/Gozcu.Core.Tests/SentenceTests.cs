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

    [Fact] public void DefaultIsCtrlAltN()
    {
        Assert.Equal("Ctrl+Alt+N", Shortcut.Default.ToString());
        Assert.Equal(3u, Shortcut.Default.Modifiers);
    }
}
