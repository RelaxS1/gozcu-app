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
        if (issues.All(i => i is null)) Save();
        return issues;
    }
}
