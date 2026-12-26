using System.Text.Json;

namespace Gozcu.Core;

/// <summary>
/// Ferdium'da Telegram Web'in A sürümünden bildirim gelmiyor (ferdium-app#2521). Ferdium her servisin klasöründeki
/// <c>user.js</c> dosyasını sayfaya yükler; düzeltme oraya konur, Ferdium'un kendi dosyalarına dokunulmaz. Aynı dosya K
/// sürümünde sohbet listesindeki kişilerin kullanıcı adını satıra işaretler (<see cref="TelegramListMark"/>).
/// (Mac: GozcuCore/FerdiumTelegramFix.swift ile aynı kurallar.)
/// </summary>
public static class FerdiumTelegramFix
{
    public enum Status
    {
        /// <summary>Ferdium'da Telegram servisi yok.</summary>
        NoTelegram,
        /// <summary>Düzeltme yerinde.</summary>
        Installed,
        /// <summary>Şimdi yazıldı; Ferdium'daki Telegram yeniden yüklenince çalışır.</summary>
        Written,
        /// <summary>Klasörde kullanıcının kendi <c>user.js</c> dosyası var: dokunulmaz.</summary>
        OwnScript,
        Removed,
        Failed,
    }

    const string Mark = "// Gozcu: Ferdium Telegram bildirimi";
    const string Template = "module.exports=(config,Ferdium)=>{//Writeyourscriptshereconsole.log(\"Hello,World!\",config);};";

    public static string Script { get; } = ReadScript();

    static string ReadScript()
    {
        using var stream = typeof(FerdiumTelegramFix).Assembly.GetManifestResourceStream("ferdium-telegram.js")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <param name="recipe">Ferdium veri klasöründeki <c>recipes\telegram</c>.</param>
    public static Status Apply(string recipe, bool enabled)
    {
        var file = Path.Combine(recipe, "user.js");
        try
        {
            if (!IsTelegram(Path.Combine(recipe, "package.json"))) return Status.NoTelegram;
            var current = File.Exists(file) ? File.ReadAllText(file) : null;
            var ours = current?.StartsWith(Mark, StringComparison.Ordinal) == true;
            var builtIn = new[] { "index.js", "webview.js" }.Select(name => Path.Combine(recipe, name))
                .Any(path => File.Exists(path) && File.ReadAllText(path).Contains("showMessageNotification", StringComparison.Ordinal));
            if (!enabled)
            {
                if (ours) File.Delete(file);
                return Status.Removed;
            }
            // Ferdium'un tarifi bildirimi kendisi düzelttiyse yalnız liste işareti kalır (çift bildirim olmasın).
            var script = builtIn ? Script.Replace("fixNotifications = true", "fixNotifications = false") : Script;
            if (current == script) return Status.Installed;
            // Ferdium'un "Open user.js" düğmesiyle oluşturduğu boş örnek kullanıcının dosyası sayılmaz.
            if (current is not null && !ours && string.Concat(current.Where(c => !char.IsWhiteSpace(c))) != Template) return Status.OwnScript;
            var temp = file + ".gozcu";
            File.WriteAllText(temp, script);
            File.Move(temp, file, overwrite: true);
            return Status.Written;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Status.Failed; }
    }

    static bool IsTelegram(string package)
    {
        if (!File.Exists(package)) return false;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(package));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("id", out var id)
                && id.ValueKind == JsonValueKind.String && id.GetString() == "telegram";
        }
        catch (JsonException) { return false; }
    }
}
