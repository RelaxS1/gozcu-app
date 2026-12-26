using Gozcu.Core;

namespace Gozcu.App;

/// <summary>Ana pencerenin kabuktan istedikleri (önizlemede tepsisiz, kancasız bir yer tutucu kullanılır).</summary>
public interface IShellHost
{
    Dictionary<string, string> SeenWindows { get; }
    bool Exiting { get; }
    Updater Updater { get; }
    /// <summary>Sessiz kurulum olmadı: "Güncelle" düğmesi gösterilir.</summary>
    bool UpdateNeedsClick { get; }
    void UpdateCard();
    /// <summary>Ferdium'daki Telegram bildirim düzeltmesini ayara göre kurar ya da kaldırır.</summary>
    Task FixFerdiumAsync();
    void ResetCardPlace();
    void OpenVoice();
    void InstallUpdate();
    /// <summary>Noktalama düzeltici kısayolu (kapalıysa null). Hata metni ya da null.</summary>
    string? ApplySentence(bool enabled, Shortcut? shortcut);
    Shortcut? ActiveSentenceShortcut { get; }
}

public sealed class PreviewHost : IShellHost
{
    public Dictionary<string, string> SeenWindows { get; } = new();
    public bool Exiting => false;
    public Updater Updater { get; } = new();
    public bool UpdateNeedsClick => true;
    public void UpdateCard() { }
    public Task FixFerdiumAsync() => Task.CompletedTask;
    public void ResetCardPlace() { }
    public void OpenVoice() { }
    public void InstallUpdate() { }
    public string? ApplySentence(bool enabled, Shortcut? shortcut) { ActiveSentenceShortcut = enabled ? shortcut : null; return null; }
    public Shortcut? ActiveSentenceShortcut { get; private set; } = Shortcut.Default;
}
