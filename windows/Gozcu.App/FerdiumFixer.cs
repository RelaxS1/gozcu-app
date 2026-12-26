using System.Diagnostics;
using System.Windows.Threading;
using Gozcu.Core;
using Status = Gozcu.Core.FerdiumTelegramFix.Status;

namespace Gozcu.App;

/// <summary>Ferdium'daki Telegram bildirim düzeltmesini yerinde tutar (Ferdium tarifi güncelleyip silerse geri yazar).</summary>
public sealed class FerdiumFixer : IDisposable
{
    readonly AppSettings settings;
    readonly Action<string, string> notify;
    readonly string recipe;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(10) };

    public static string DefaultRecipe => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ferdium", "recipes", "telegram");

    /// <summary>Genel sayfasındaki durum yazısı (son denetim).</summary>
    public static string StatusText { get; private set; } = "";

    public FerdiumFixer(AppSettings settings, Action<string, string> notify, string? recipe = null)
    {
        this.settings = settings;
        this.notify = notify;
        this.recipe = recipe ?? DefaultRecipe;
        timer.Tick += (_, _) => _ = CheckAsync();
    }

    public void Start()
    {
        timer.Start();
        _ = CheckAsync();
    }

    public async Task<Status> CheckAsync()
    {
        var enabled = settings.FerdiumTelegram;
        var (status, opened) = await Task.Run(() => (FerdiumTelegramFix.Apply(recipe, enabled), OpenedAt()));
        if (status == Status.Written)
        {
            Log.Write("ferdium: Telegram bildirim düzeltmesi yazıldı");
            if (opened is not null) notify("Ferdium’da Telegram bildirimi düzeltildi", "Çalışması için Ferdium’u bir kez kapatıp aç.");
        }
        StatusText = Describe(status, opened);
        return status;
    }

    string Describe(Status status, DateTime? opened) => status switch
    {
        Status.NoTelegram => "Ferdium’da Telegram bulunamadı.",
        Status.OwnScript => "Telegram servisinde kendi user.js dosyan var; Gözcü ona dokunmadı.",
        Status.NotNeeded => "Ferdium artık bunu kendisi yapıyor.",
        Status.Removed => "Kapalı.",
        Status.Failed => "Yazılamadı; Gözcü 10 dakikada bir yeniden dener.",
        _ => opened is { } at && File.GetLastWriteTime(Path.Combine(recipe, "user.js")) > at
            ? "Kuruldu. Çalışması için Ferdium’u bir kez kapatıp aç." : "Kurulu.",
    };

    /// <summary>Açık Ferdium'un başladığı an (kapalıysa null).</summary>
    static DateTime? OpenedAt()
    {
        DateTime? first = null;
        foreach (var process in Process.GetProcessesByName("Ferdium"))
            using (process)
            {
                try { if (first is null || process.StartTime < first) first = process.StartTime; }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        return first;
    }

    public void Dispose() => timer.Stop();
}
