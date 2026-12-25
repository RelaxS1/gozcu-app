using Gozcu.Core;

namespace Gozcu.App;

/// <summary>Hazır Yanıtlar kitaplığı + kancaya bildirme. Bozuk dosyanın üzerine yazmaz.</summary>
public sealed class RepliesStore
{
    readonly string path;
    readonly bool persists;
    public ReadyReplyLibrary Library { get; private set; }
    public string LoadError { get; } = "";
    public event Action? Changed;

    public RepliesStore(string path, bool persists = true)
    {
        this.path = path;
        this.persists = persists;
        try { Library = ReadyReplyLibrary.Load(path); }
        catch (Exception e)
        {
            Library = new ReadyReplyLibrary();
            LoadError = "Hazır Yanıtlar dosyası okunamadı; dosyaya dokunulmadı: " + e.Message;
            this.persists = false;
        }
    }

    public void Save()
    {
        if (persists) Library.Save(path);
        Changed?.Invoke();
    }

    public List<ReadyReplyIssue?> Import(IReadOnlyList<(string, string, string)> items)
    {
        var issues = Library.Import(items);
        if (issues.All(i => i is null)) { Library.SyncWithPayda(snippets, out _); Save(); }
        return issues;
    }

    IReadOnlyList<PaydaSnippet> snippets = [];

    /// <summary>
    /// Payda metinleri değişince aktarılmış yanıtlar da güncellenir. Metni değişecekse dosyanın önceki hâli yanına saklanır
    /// (HazirYanitlar.json.onceki). Dönüş: metni yenilenen yanıt sayısı.
    /// </summary>
    public int SyncPayda(IReadOnlyList<PaydaSnippet> fresh)
    {
        snippets = fresh;
        if (LoadError.Length > 0) return 0;
        var updated = Library.SyncWithPayda(fresh, out var linked);
        if (updated.Count == 0 && !linked) return 0;
        if (updated.Count > 0 && persists && File.Exists(path))
            try { File.Copy(path, path + ".onceki", overwrite: true); } catch (Exception e) { Log.Write("hazır yanıt yedeği: " + e.GetType().Name); }
        Save();
        return updated.Count;
    }
}
