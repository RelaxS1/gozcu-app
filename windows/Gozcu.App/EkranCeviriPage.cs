using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Ekran Çeviri (ayrı uygulama, açık depo RelaxS1/EkranCeviri) için kurucu: GitHub'daki son sürümü sorar,
/// <c>EkranCeviri.exe</c> paketini indirir, SHA-256'yı GitHub'ın verdiği özetle (digest) doğrular, tutmazsa siler.
/// Kurulum yeri <c>%LOCALAPPDATA%\Gozcu\Araclar\EkranCeviri\</c>; kurulu sürüm aynı klasörde <c>kurulum.json</c>.
/// "Gözcü açılınca başlat" ayarı Gözcü'nün veri klasöründe ayrı bir dosyadadır (<c>ekran-ceviri.json</c>).
/// İnternete yalnız sürüm sorgusu ve indirme için çıkar; Ekran Çeviri'ye hiçbir veri aktarılmaz.
/// </summary>
public sealed class EkranCeviriTool
{
    public const string Repository = "RelaxS1/EkranCeviri";
    public const string AssetName = "EkranCeviri.exe";
    const string ProcessName = "EkranCeviri";
    /// <summary>Ekran Çeviri'nin tek kopya kilidi (Program.cs): başka adla çalışan kopyayı da görür.</summary>
    const string MutexName = @"Local\EkranCeviri.TekOrnek";
    public static readonly Uri LatestUrl = new($"https://api.github.com/repos/{Repository}/releases/latest");

    /// <summary>Sınama kullanıcının klasörüne dokunmasın diye değiştirebilir.</summary>
    public static string DefaultFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gozcu", "Araclar", "EkranCeviri");
    public static string SettingsPath => Path.Combine(AppPaths.Root, "ekran-ceviri.json");
    /// <summary>Başlatırken verilen bağımsız değişkenler (sınama "--sinama" verir: Ekran Çeviri ayarlarını diske yazmaz).</summary>
    public static string LaunchArguments { get; set; } = "";

    static EkranCeviriTool? shared;
    public static EkranCeviriTool Shared { get => shared ??= new EkranCeviriTool(); set => shared = value; }

    public sealed record Release(string Version, Uri DownloadUrl, string? Sha256, long Size);
    sealed record InstallState(string Version, string Sha256, DateTimeOffset InstalledAt);
    sealed record ToolSettings(bool StartWithGozcu);

    readonly HttpClient http;
    public string Folder { get; }
    public string ExePath => Path.Combine(Folder, AssetName);
    string StatePath => Path.Combine(Folder, "kurulum.json");
    public Release? Latest { get; private set; }
    public DateTimeOffset? LastCheck { get; private set; }
    public bool Busy { get; private set; }
    public event Action? Changed;

    public EkranCeviriTool(HttpMessageHandler? handler = null, string? folder = null)
    {
        http = handler is null ? new HttpClient() : new HttpClient(handler);
        http.Timeout = TimeSpan.FromMinutes(15);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Gozcu-Araclar");
        Folder = folder ?? DefaultFolder;
    }

    // ---------- Sürüm ----------

    /// <summary>GitHub "son sürüm" yanıtından EkranCeviri.exe paketi. Bağlantı yalnız https + github.com / *.githubusercontent.com.</summary>
    public static Release? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
            if (!root.TryGetProperty("tag_name", out var tagEl) || tagEl.GetString() is not { } tag) return null;
            var version = tag.StartsWith('v') ? tag[1..] : tag;
            if (!ReleaseUpdate.IsNewer(version, "0")) return null;   // bozuk sürüm adı
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            foreach (var asset in assets.EnumerateArray())
            {
                if (!asset.TryGetProperty("name", out var n) || n.GetString() != AssetName) continue;
                if (!asset.TryGetProperty("browser_download_url", out var u) || !Uri.TryCreate(u.GetString(), UriKind.Absolute, out var url)) return null;
                if (url.Scheme != "https" || !(url.Host == "github.com" || url.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))) return null;
                string? sha = null;
                if (asset.TryGetProperty("digest", out var dg) && dg.GetString() is { } raw && raw.StartsWith("sha256:", StringComparison.Ordinal))
                {
                    var hex = raw["sha256:".Length..].ToLowerInvariant();
                    if (hex.Length == 64 && hex.All(Uri.IsHexDigit)) sha = hex;
                }
                var size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var bytes) ? bytes : 0;
                return new Release(version, url, sha, size);
            }
            return null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Son sürümü sorar (<see cref="Latest"/> dolar). Kullanıcıya gösterilecek kısa metin döner.</summary>
    public async Task<string> CheckAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode) return $"GitHub şu an yanıt vermedi ({(int)response.StatusCode}). Biraz sonra yeniden dene.";
            var found = Parse(await response.Content.ReadAsStringAsync());
            if (found is null) return "GitHub'daki son sürümde EkranCeviri.exe bulunamadı.";
            Latest = found;
            LastCheck = DateTimeOffset.Now;
            Changed?.Invoke();
            return UpdateAvailable ? $"Yeni sürüm var: {found.Version}" : $"Son sürüm: {found.Version}";
        }
        catch (Exception e)
        {
            Log.Write("ekran çeviri sürüm denetimi: " + e.GetType().Name);
            return "GitHub'a ulaşılamadı. İnternet bağlantını denetle.";
        }
    }

    public bool IsInstalled => File.Exists(ExePath);

    /// <summary>Kurulu sürüm (kurulum.json; yoksa dosyanın sürüm bilgisi). Kurulu değilse null.</summary>
    public string? InstalledVersion
    {
        get
        {
            if (!IsInstalled) return null;
            try
            {
                if (File.Exists(StatePath) && JsonSerializer.Deserialize<InstallState>(File.ReadAllText(StatePath)) is { Version.Length: > 0 } state)
                    return state.Version;
            }
            catch (Exception e) { Log.Write("ekran çeviri kurulum.json: " + e.GetType().Name); }
            var product = FileVersionInfo.GetVersionInfo(ExePath).ProductVersion ?? "";
            var plus = product.IndexOf('+');
            return (plus >= 0 ? product[..plus] : product) is { Length: > 0 } v ? v : "?";
        }
    }

    public bool UpdateAvailable => IsInstalled && Latest is { } latest && InstalledVersion is { } current && ReleaseUpdate.IsNewer(latest.Version, current);

    // ---------- Kurulum ----------

    /// <summary>
    /// İndirir ve SHA-256'yı GitHub özetiyle doğrular (özet yoksa ya da tutmazsa kurmaz, dosyayı siler). Ekran Çeviri
    /// açıksa kapatır, yenisini koyar ve yeniden açar.
    /// </summary>
    public async Task InstallAsync(Release release, IProgress<(long Done, long Total)>? progress = null)
    {
        if (Busy) throw new InvalidOperationException("Başka bir indirme sürüyor.");
        if (release.Sha256 is not { } expected) throw new InvalidDataException("GitHub bu sürüm için SHA-256 özeti vermedi; güvenlik için kurulmadı.");
        Busy = true;
        Changed?.Invoke();
        var part = ExePath + ".indiriliyor";
        try
        {
            Directory.CreateDirectory(Folder);
            string actual;
            using (var response = await http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? release.Size;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var source = await response.Content.ReadAsStreamAsync();
                await using (var file = File.Create(part))
                {
                    var buffer = new byte[81920];
                    long done = 0, reported = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer)) > 0)
                    {
                        await file.WriteAsync(buffer.AsMemory(0, read));
                        hash.AppendData(buffer, 0, read);
                        done += read;
                        if (done - reported >= 1_000_000) { reported = done; progress?.Report((done, total)); }
                    }
                    progress?.Report((done, total));
                }
                actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
            if (actual != expected)
            {
                File.Delete(part);
                throw new InvalidDataException("İndirilen dosya bozuk (SHA-256 tutmadı); silindi, kurulmadı.");
            }
            var wasRunning = IsRunning;
            if (wasRunning) await CloseAsync();
            File.Move(part, ExePath, overwrite: true);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(new InstallState(release.Version, actual, DateTimeOffset.Now)));
            Log.Write($"ekran çeviri kuruldu: {release.Version}");
            if (wasRunning) Start();
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            throw;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    // ---------- Aç / kapat ----------

    public static bool IsRunning
    {
        get
        {
            var processes = Process.GetProcessesByName(ProcessName);
            foreach (var p in processes) p.Dispose();
            if (processes.Length > 0) return true;
            if (Mutex.TryOpenExisting(MutexName, out var mutex)) { mutex.Dispose(); return true; }
            return false;
        }
    }

    /// <summary>Kurulu Ekran Çeviri'yi açar (zaten açıksa dokunmaz). Hata metni ya da null.</summary>
    public string? Start()
    {
        if (!IsInstalled) return "Ekran Çeviri kurulu değil.";
        if (IsRunning) return null;
        try
        {
            Process.Start(new ProcessStartInfo(ExePath, LaunchArguments) { UseShellExecute = false, WorkingDirectory = Folder })?.Dispose();
            Log.Write("ekran çeviri açıldı");
            return null;
        }
        catch (Exception e)
        {
            Log.Write("ekran çeviri açılamadı: " + e.Message);
            return "Ekran Çeviri açılamadı: " + e.Message;
        }
    }

    /// <summary>
    /// Ekran Çeviri'yi kapatır. Önce Windows'un oturum kapanırken gönderdiği iletiyle nazikçe (uygulama kendi kapanır,
    /// tepsi simgesini kaldırır, hafızasını kaydeder); 6 sn içinde kapanmazsa zorla. Açık değilse null, nazikçe kapandıysa
    /// true, zorla kapatıldıysa false.
    /// </summary>
    public static async Task<bool?> CloseAsync()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        if (processes.Length == 0) return null;
        try
        {
            var ids = processes.Select(p => (uint)p.Id).ToHashSet();
            await Task.Run(() =>
            {
                var windows = WindowsOf(ids);
                foreach (var hwnd in windows) SendMessageTimeout(hwnd, WM_QUERYENDSESSION, IntPtr.Zero, ENDSESSION_CLOSEAPP, SMTO_ABORTIFHUNG, 2000, out _);
                foreach (var hwnd in windows) SendMessageTimeout(hwnd, WM_ENDSESSION, new IntPtr(1), ENDSESSION_CLOSEAPP, SMTO_ABORTIFHUNG, 2000, out _);
            });
            var graceful = true;
            foreach (var p in processes)
            {
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                try { await p.WaitForExitAsync(wait.Token); }
                catch (OperationCanceledException)
                {
                    graceful = false;
                    try { p.Kill(entireProcessTree: true); await p.WaitForExitAsync(); } catch (Exception e) { Log.Write("ekran çeviri kapatılamadı: " + e.Message); }
                }
            }
            Log.Write("ekran çeviri kapatıldı" + (graceful ? "" : " (zorla)"));
            return graceful;
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    /// <summary>Sürece ait üst düzey (gizliler dâhil) ve yalnız-ileti pencereleri.</summary>
    public static List<IntPtr> WindowsOf(IReadOnlySet<uint> processIds)
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (processIds.Contains(pid)) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        var after = IntPtr.Zero;
        for (var i = 0; i < 4096; i++)
        {
            after = FindWindowEx(HWND_MESSAGE, after, null, null);
            if (after == IntPtr.Zero) break;
            GetWindowThreadProcessId(after, out var pid);
            if (processIds.Contains(pid)) found.Add(after);
        }
        return found;
    }

    // ---------- "Gözcü açılınca başlat" ----------

    public static bool StartWithGozcu
    {
        get
        {
            try { return File.Exists(SettingsPath) && JsonSerializer.Deserialize<ToolSettings>(File.ReadAllText(SettingsPath))?.StartWithGozcu == true; }
            catch (Exception e) { Log.Write("ekran-ceviri.json: " + e.GetType().Name); return false; }
        }
        set
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new ToolSettings(value)));
            }
            catch (Exception e) { Log.Write("ekran-ceviri.json yazılamadı: " + e.Message); }
        }
    }

    /// <summary>Gözcü açılırken: ayar açıksa ve kuruluysa Ekran Çeviri'yi de başlatır. Hata metni ya da null.</summary>
    public static string? StartIfWanted()
    {
        try
        {
            if (!StartWithGozcu || !Shared.IsInstalled || IsRunning) return null;
            return Shared.Start();
        }
        catch (Exception e)
        {
            Log.Write("ekran çeviri başlatma: " + e.Message);
            return e.Message;
        }
    }

    // ---------- Win32 ----------

    const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016, SMTO_ABORTIFHUNG = 0x0002;
    static readonly IntPtr ENDSESSION_CLOSEAPP = new(0x00000001);
    static readonly IntPtr HWND_MESSAGE = new(-3);
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
}

/// <summary>
/// Ana penceredeki "Ekran Çeviri" sayfası (Mac Gözcü'deki araç). Durum (kurulu mu, sürüm, çalışıyor mu), Kur ve aç / Aç /
/// Kapat / Güncelle, "Gözcü açılınca başlat" ve kısa kullanım. Görünürken 2 sn'de bir durumu tazeler; sürümü en çok
/// 6 saatte bir sorar.
/// </summary>
public sealed class EkranCeviriPage : ContentControl
{
    readonly EkranCeviriTool tool;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    string shownState = "";
    string message = "";
    Brush? messageColor;
    TextBlock? progressText;

    public EkranCeviriPage(EkranCeviriTool? tool = null)
    {
        this.tool = tool ?? EkranCeviriTool.Shared;
        timer.Tick += (_, _) => RefreshIfChanged();
        void OnToolChanged() => Dispatcher.BeginInvoke(Render);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                this.tool.Changed += OnToolChanged;
                timer.Start();
                RefreshIfChanged();
                if (!this.tool.Busy && (this.tool.LastCheck is not { } last || DateTimeOffset.Now - last > TimeSpan.FromHours(6))) _ = CheckQuietly();
            }
            else
            {
                this.tool.Changed -= OnToolChanged;
                timer.Stop();
            }
        };
        Render();
    }

    async Task CheckQuietly()
    {
        await tool.CheckAsync();
        Render();
    }

    string State() => $"{tool.IsInstalled}|{tool.InstalledVersion}|{EkranCeviriTool.IsRunning}|{tool.Latest?.Version}|{tool.Busy}";

    void RefreshIfChanged()
    {
        if (State() != shownState) Render();
    }

    void Say(string text, Brush? color = null)
    {
        message = text;
        messageColor = color;
        Render();
    }

    static Border Section(string title, string? subtitle, params UIElement[] children)
    {
        var column = Ui.Column(4, Ui.Text(title, 15, FontWeights.SemiBold));
        if (subtitle is not null) column.Children.Add(Ui.Caption(subtitle, wrap: true));
        foreach (var child in children) Ui.Add(column, child, 10);
        var box = Ui.Box(column, Ui.Layer, 10, new Thickness(16, 12, 16, 14));
        box.Margin = new Thickness(0, 0, 0, 12);
        return box;
    }

    static string Megabytes(long bytes) => $"{Math.Max(1, (bytes + 500_000) / 1_000_000)} MB";

    public void Render()
    {
        shownState = State();
        var installed = tool.IsInstalled;
        var running = EkranCeviriTool.IsRunning;
        var version = tool.InstalledVersion;
        var page = new StackPanel();

        var pill = running ? Ui.Pill("Çalışıyor", Ui.Green, Ui.Wash(Ui.Green, 0x26))
            : installed ? Ui.Pill("Kapalı", Ui.Secondary, Ui.Wash(Ui.Secondary, 0x1C))
            : Ui.Pill("Kurulu değil", Ui.Orange, Ui.Wash(Ui.Orange, 0x22));
        var detail = installed ? $"Sürüm {version}" + (tool.UpdateAvailable ? $" · yeni sürüm hazır: {tool.Latest!.Version}" : tool.Latest is not null ? " · güncel" : "")
            : "İlk kullanımda GitHub’dan indirilir" + (tool.Latest is { Size: > 0 } latest ? $" (yaklaşık {Megabytes(latest.Size)})" : "") + "; kurulum gerekmez.";
        var statusRow = Ui.Row(10, pill, Ui.Caption(detail));

        var buttons = Ui.Row(8);
        void AddButton(Button button) => Ui.Add(buttons, button, 8);
        if (!installed)
            AddButton(Ui.Button(Ui.IconLabel("", "Kur ve aç"), () => _ = InstallAndOpen(), primary: true));
        else if (tool.UpdateAvailable)
            AddButton(Ui.Button(Ui.IconLabel("", $"Güncelle ({tool.Latest!.Version})"), () => _ = InstallAndOpen(), primary: true));
        if (installed && !running)
            AddButton(Ui.Button(Ui.IconLabel("", "Aç"), Open, primary: !tool.UpdateAvailable));
        if (running)
            AddButton(Ui.Button(Ui.IconLabel("", "Kapat"), () => _ = Close()));
        if (installed)
        {
            AddButton(Ui.Button("Güncellemeyi denetle", () => _ = CheckNow(), small: true));
            AddButton(Ui.Button("Klasörü aç", () => { try { Process.Start("explorer.exe", tool.Folder); } catch { } }, small: true));
        }
        foreach (var child in buttons.Children) if (child is Button each) each.IsEnabled = !tool.Busy;

        progressText = Ui.Text(message, 12, color: messageColor ?? Ui.Secondary, wrap: true);
        progressText.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        page.Children.Add(Section("Ekran Çeviri",
            "Sohbetteki Almanca mesajları (İsviçre, Bavyera gibi lehçeler dâhil) balonların üstüne Türkçe yazar. " +
            "Ayrı bir uygulamadır; Gözcü onu indirir, açar, kapatır ve günceller.",
            statusRow, buttons, progressText,
            Ui.Check("Gözcü açılınca Ekran Çeviri’yi de başlat", EkranCeviriTool.StartWithGozcu, v => EkranCeviriTool.StartWithGozcu = v),
            Ui.Caption($"Kaynak: github.com/{EkranCeviriTool.Repository} (açık kaynak). İndirilen dosya GitHub’ın verdiği SHA-256 özetiyle " +
                       "doğrulanır; tutmazsa silinir, kurulmaz.", wrap: true)));

        page.Children.Add(Section("Nasıl kullanılır", null,
            Ui.Column(6,
                Ui.Text("1. Saatin yanındaki yeşil “ç” simgesine çift tıkla. Simge görünmüyorsa saatin solundaki küçük oka bak.", 13, wrap: true),
                Ui.Text("2. Sohbetin olduğu alanı fareyle çerçevele. Çeviriler balonların üstüne oturur; sohbet yine senindir, tıklayıp yazabilirsin.", 13, wrap: true),
                Ui.Text("3. Çevirinin üstündeki çubuk: Canlı açıkken yeni mesajlar kendiliğinden çevrilir; Cevap öner, Kopyala ve Kapat da orada.", 13, wrap: true),
                Ui.Text("4. Kendi mesajın: mesaj kutusuna Türkçe yaz, Ctrl+Alt+C’ye bas → karşındakinin lehçesiyle Almancaya çevrilir.", 13, wrap: true)),
            Ui.Caption("İlk açılışta yapay zekâ (xAI Grok) anahtarı sorulur. Anahtarsız da ücretsiz motorla çalışır ama lehçelerde zayıftır. " +
                       "Anahtarı sonradan girmek için: simgeye sağ tıkla → Gelişmiş → Yapay Zekâ Anahtarı.", wrap: true),
            Ui.Caption("Almanca yazı tanıma eksikse: Windows Ayarlar → Saat ve dil → Dil ve bölge → Almanca ekle (“Temel yazma” işaretli).", wrap: true)));

        page.Children.Add(Section("Gizlilik", null,
            Ui.Caption("Yazı tanıma bu bilgisayarda yapılır; ekran görüntüsü hiçbir yere gönderilmez. Çeviri için yalnız okunan metin, " +
                       "Ekran Çeviri’de seçtiğin motora gider. Gözcü Ekran Çeviri’ye veri aktarmaz; internete yalnız GitHub’dan sürüm sorup indirmek için çıkar.", wrap: true)));
        Content = page;
    }

    void Open()
    {
        if (tool.Start() is { } problem) { Say(problem, Ui.Red); return; }
        Say("Ekran Çeviri açıldı. Simgesi saatin yanında (yeşil “ç”).", Ui.Green);
    }

    async Task Close()
    {
        var result = await EkranCeviriTool.CloseAsync();
        Say(result is null ? "Ekran Çeviri zaten kapalı." : "Ekran Çeviri kapatıldı.");
    }

    async Task CheckNow()
    {
        Say("Denetleniyor…");
        Say(await tool.CheckAsync());
    }

    async Task InstallAndOpen()
    {
        if (tool.Busy) return;
        try
        {
            if (tool.Latest is null)
            {
                Say("GitHub’a soruluyor…");
                var answer = await tool.CheckAsync();
                if (tool.Latest is null) { Say(answer, Ui.Red); return; }
            }
            var release = tool.Latest!;
            var update = tool.IsInstalled;
            Say($"İndiriliyor… 0 / {Megabytes(release.Size)}");
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                if (progressText is not null) progressText.Text = $"İndiriliyor… {Megabytes(p.Done)} / {Megabytes(p.Total)}";
            });
            await tool.InstallAsync(release, progress);
            if (!EkranCeviriTool.IsRunning && tool.Start() is { } problem) { Say(problem, Ui.Red); return; }
            Say(update ? $"Ekran Çeviri {release.Version} sürümüne güncellendi ve açıldı." : "Kuruldu ve açıldı. Simgesi saatin yanında (yeşil “ç”).", Ui.Green);
        }
        catch (InvalidDataException e) { Say(e.Message, Ui.Red); }
        catch (Exception e)
        {
            Log.Write("ekran çeviri kurulum: " + e.Message);
            Say("İndirilemedi: " + e.Message, Ui.Red);
        }
    }
}
