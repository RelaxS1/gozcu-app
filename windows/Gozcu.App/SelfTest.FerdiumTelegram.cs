using System.IO;
using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>Ferdium Telegram bildirim düzeltmesi: gerçek uygulama yolu (ayar + durum yazısı), geçici klasörde.</summary>
    static async Task FerdiumTelegramTest(Report r)
    {
        var recipe = Path.Combine(Path.GetTempPath(), "gozcu-ferdium-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(recipe);
        try
        {
            File.WriteAllText(Path.Combine(recipe, "package.json"), """{"id":"telegram","version":"3.4.5"}""");
            var settings = new AppSettings();
            using var fixer = new FerdiumFixer(settings, (_, _) => { }, recipe);
            var first = await fixer.CheckAsync();
            var again = await fixer.CheckAsync();
            r.Check(settings.FerdiumTelegram && first == FerdiumTelegramFix.Status.Written && again == FerdiumTelegramFix.Status.Installed
                    && FerdiumFixer.StatusText.StartsWith("Kurul", StringComparison.Ordinal),
                "ferdium: Telegram bildirim düzeltmesi kendiliğinden yazıldı ve yerinde duruyor", FerdiumFixer.StatusText);
            settings.FerdiumTelegram = false;
            var off = await fixer.CheckAsync();
            r.Check(off == FerdiumTelegramFix.Status.Removed && !File.Exists(Path.Combine(recipe, "user.js")),
                "ferdium: ayar kapatılınca düzeltme kaldırıldı", FerdiumFixer.StatusText);
        }
        finally { Directory.Delete(recipe, true); }
    }
}
