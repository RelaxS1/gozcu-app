using Gozcu.Core;
using Xunit;
using Status = Gozcu.Core.FerdiumTelegramFix.Status;

namespace Gozcu.Core.Tests;

public sealed class FerdiumTelegramFixTests : IDisposable
{
    readonly string recipe = Path.Combine(Path.GetTempPath(), "gozcu-ferdium-" + Guid.NewGuid().ToString("N"));
    string Script => Path.Combine(recipe, "user.js");

    void Put(string name, string text) => File.WriteAllText(Path.Combine(recipe, name), text);
    Status Apply(bool on = true) => FerdiumTelegramFix.Apply(recipe, on);

    void Telegram()
    {
        Directory.CreateDirectory(recipe);
        Put("package.json", """{"id":"telegram","version":"3.4.5"}""");
        Put("webview.js", "module.exports = () => {};");
    }

    public void Dispose() { if (Directory.Exists(recipe)) Directory.Delete(recipe, true); }

    [Fact]
    public void NothingIsWrittenWithoutTheTelegramService()
    {
        Assert.Equal(Status.NoTelegram, Apply());
        Directory.CreateDirectory(recipe);
        Put("package.json", """{"id":"whatsapp"}""");
        Assert.Equal(Status.NoTelegram, Apply());
        Assert.False(File.Exists(Script));
    }

    [Fact]
    public void WrittenOnceAndRenewedAndRemoved()
    {
        Telegram();
        Assert.Equal(Status.Written, Apply());
        Assert.Equal(Status.Installed, Apply());
        Put("user.js", FerdiumTelegramFix.Script.Replace("surum 2", "surum 1"));
        Assert.Equal(Status.Written, Apply());
        Assert.Equal(FerdiumTelegramFix.Script, File.ReadAllText(Script));
        Assert.Equal(Status.Removed, Apply(false));
        Assert.False(File.Exists(Script));
    }

    [Fact]
    public void FerdiumsEmptyTemplateIsReplacedButOwnScriptIsKept()
    {
        Telegram();
        Put("user.js", "module.exports = (config, Ferdium) => {\r\n  // Write your scripts here\r\n  console.log(\"Hello, World!\", config);\r\n};\r\n");
        Assert.Equal(Status.Written, Apply());
        Put("user.js", "module.exports = () => { /* benim */ };");
        Assert.Equal(Status.OwnScript, Apply());
        Apply(false);
        Assert.Contains("benim", File.ReadAllText(Script));
    }

    [Fact]
    public void OnlyListMarksRemainWhenFerdiumFixesNotifications()
    {
        Telegram();
        Apply();
        Put("index.js", "x = 'showMessageNotification'");
        Assert.Equal(Status.Written, Apply());
        Assert.Equal(Status.Installed, Apply());
        Assert.Contains("fixNotifications = false", File.ReadAllText(Script));
    }
}
