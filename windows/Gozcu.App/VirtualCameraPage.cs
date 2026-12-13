using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Gozcu.Core;
using Microsoft.Win32;

namespace Gozcu.App;

sealed class VirtualCameraController : IDisposable
{
    sealed class Settings
    {
        public string Token { get; set; } = Guid.NewGuid().ToString();
        public bool Automatic { get; set; }
        public bool Configured { get; set; }
        public Dictionary<string, string> Videos { get; set; } = new(StringComparer.Ordinal);
    }

    static string Folder => Path.Combine(AppPaths.Root, "Sanal Kamera");
    static string SettingsPath => Path.Combine(Folder, "ayarlar.json");
    readonly PaydaService payda;
    readonly DispatcherTimer timer;
    readonly VirtualCameraProfile profile = ToolboxCatalog.Shared.VirtualCamera;
    readonly CancellationTokenSource lifetime = new();
    readonly Settings settings;
    readonly VirtualCameraFeed feed;
    CancellationTokenSource? conversion;
    string? portraitDevice;
    string? verifiedDevice;
    bool probing;
    DateTime lastProbe;
    DateTime nextReconnect;
    int reconnectAttempts;
    ChatIdentity? liveChat;

    public event Action? Changed;
    public bool Installed { get; private set; }
    public bool SetupStarted { get; private set; }
    public bool Ready => Installed && portraitDevice is not null && verifiedDevice == portraitDevice && feed.Connected;
    public bool Busy { get; private set; }
    public bool Reconnecting { get; private set; }
    public bool NeedsVideoTools => !VideoTools.IsInstalled;
    public string Status { get; private set; } = "";
    public string Address => feed.Url;
    public string? Active { get; private set; }
    public bool Automatic => settings.Automatic;

    public VirtualCameraController(PaydaService payda)
    {
        this.payda = payda;
        try
        {
            settings = File.Exists(SettingsPath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath)) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            settings = new();
            Status = "Sanal Kamera ayarları okunamadı.";
        }
        feed = new VirtualCameraFeed(settings.Token);
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        bool ready = false;
        timer.Tick += async (_, _) =>
        {
            RetryConnection();
            portraitDevice = Installed ? SplitCamDevice.FindPortrait() : null;
            if (!feed.Connected || portraitDevice is null || portraitDevice != verifiedDevice)
                verifiedDevice = null;
            if (portraitDevice is { } name && feed.Connected && verifiedDevice is null && !probing &&
                VideoTools.IsInstalled && DateTime.UtcNow - lastProbe >= TimeSpan.FromSeconds(4))
            {
                probing = true;
                lastProbe = DateTime.UtcNow;
                try
                {
                    if (await SplitCamDevice.HasFrameAsync(name, lifetime.Token) && feed.Connected && portraitDevice == name)
                        verifiedDevice = name;
                }
                finally { probing = false; }
            }
            if (ready == Ready) return;
            ready = Ready;
            if (ready)
            {
                VirtualCameraInstall.HideWindow();
                if (!Busy) Status = "";
                if (!settings.Configured)
                {
                    settings.Configured = true;
                    try { Save(); }
                    catch (Exception e) { Status = e.Message; }
                }
            }
            Changed?.Invoke();
        };
        payda.ChatChanged += Sync;
        payda.Changed += Sync;
        if (Automatic || settings.Configured)
        {
            SetupStarted = true;
            Prepare();
        }
    }

    void Prepare()
    {
        try
        {
            Installed = VirtualCameraInstall.Installed() is not null;
            portraitDevice = Installed ? SplitCamDevice.FindPortrait() : null;
            Save();
            reconnectAttempts = 0;
            nextReconnect = DateTime.MinValue;
            RetryConnection();
            timer.Start();
            Sync();
        }
        catch (Exception e) { Status = e.Message; }
        Changed?.Invoke();
    }

    void RetryConnection()
    {
        if (feed.Connected)
        {
            reconnectAttempts = 0;
            if (Reconnecting)
            {
                Reconnecting = false;
                Changed?.Invoke();
            }
            return;
        }
        if (!Installed || reconnectAttempts >= 3 || DateTime.UtcNow < nextReconnect) return;
        reconnectAttempts++;
        nextReconnect = DateTime.UtcNow.AddSeconds(4);
        Reconnecting = reconnectAttempts < 3;
        try
        {
            feed.Start();
            VirtualCameraInstall.Open(hidden: true);
        }
        catch (Exception error)
        {
            if (reconnectAttempts == 3) Status = "Kamera kaynağı başlatılamadı. " + error.Message;
        }
        Changed?.Invoke();
    }

    public async Task InstallAsync()
    {
        if (Busy) return;
        SetupStarted = true;
        Busy = true;
        Status = "Sanal kamera hazırlanıyor…";
        Changed?.Invoke();
        try
        {
            await VirtualCameraInstall.InstallRetryingDownloadAsync(lifetime.Token);
            if (!VideoTools.IsInstalled)
                await VideoTools.InstallAsync(new Progress<(string Text, double Fraction)>(p =>
                {
                    Status = p.Text;
                    Changed?.Invoke();
                }), lifetime.Token);
            Status = "";
            Prepare();
        }
        catch (OperationCanceledException) { }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            Status = "Kur’a yeniden bas. Windows yönetici onayı geldiğinde Evet’i seç.";
        }
        catch (Exception e) { Status = "Sanal kamera kurulamadı. " + e.Message; }
        finally { Busy = false; Changed?.Invoke(); }
    }

    public void OpenConnectionSettings()
    {
        try
        {
            Clipboard.SetText(Address);
            VirtualCameraInstall.Open(hidden: false);
        }
        catch (Exception e) { Status = e.Message; Changed?.Invoke(); }
    }

    public string Key(string project, string account) => project.Length + ":" + project + account;

    public string? Video(string key)
    {
        if (!settings.Videos.TryGetValue(key, out var name) || Path.GetFileName(name) != name) return null;
        var path = Path.Combine(Folder, "Videolar", name);
        return File.Exists(path) ? path : null;
    }

    public void SetAutomatic(bool enabled)
    {
        if (settings.Automatic == enabled) return;
        settings.Automatic = enabled;
        try { Save(); }
        catch (Exception e) { Status = e.Message; }
        if (enabled) Sync();
        else Select(null);
        Changed?.Invoke();
    }

    public void Play(string? path)
    {
        if (Automatic) SetAutomatic(false);
        Select(path);
    }

    void Select(string? path)
    {
        if (Active == path) return;
        Active = path;
        feed.Select(path);
        Changed?.Invoke();
    }

    public void ObserveChat(ChatIdentity? chat)
    {
        liveChat = chat;
        Sync();
    }

    void Sync()
    {
        if (!Automatic) return;
        var config = payda.Config;
        var account = payda.AccountFor(liveChat);
        Select(config is not null && account is not null && config.Accounts.Contains(account)
            ? Video(Key(config.Id, account)) : null);
    }

    public async Task AssignAsync(string key, string source)
    {
        if (Busy || !File.Exists(source)) return;
        Busy = true;
        Status = "Video hazırlanıyor…";
        Changed?.Invoke();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        conversion = cancellation;
        var folder = Path.Combine(Folder, "Videolar");
        var temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.mp4");
        try
        {
            if (!VideoTools.IsInstalled)
                await VideoTools.InstallAsync(new Progress<(string Text, double Fraction)>(p =>
                {
                    if (conversion != cancellation) return;
                    Status = p.Text;
                    Changed?.Invoke();
                }), cancellation.Token);
            Directory.CreateDirectory(folder);
            var result = await VideoProcess.RunAsync(VideoTools.Ffmpeg, profile.Arguments(source, temporary), cancellation.Token);
            if (result.ExitCode != 0) throw new VideoException(VideoRules.Friendly(result.Error));
            var name = VideoRules.UniqueBaseName(Path.GetFileNameWithoutExtension(source) + "-720p30", folder) + ".mp4";
            var old = Video(key);
            var next = Path.Combine(folder, name);
            File.Move(temporary, next);
            settings.Videos.TryGetValue(key, out var previous);
            settings.Videos[key] = name;
            try { Save(); }
            catch
            {
                if (previous is null) settings.Videos.Remove(key);
                else settings.Videos[key] = previous;
                File.Delete(next);
                throw;
            }
            if (Automatic) Sync();
            else if (old is not null && Active == old) Select(next);
            Status = "Karşılama videosu kaydedildi.";
        }
        catch (OperationCanceledException) { Status = "Dönüştürme iptal edildi."; }
        catch (Exception e) { Status = "Video hazırlanamadı. " + e.Message; }
        finally
        {
            try { File.Delete(temporary); } catch (IOException) { }
            conversion = null;
            Busy = false;
            Changed?.Invoke();
        }
    }

    public void Cancel() => conversion?.Cancel();

    void Save()
    {
        Directory.CreateDirectory(Folder);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings));
        File.Move(temp, SettingsPath, overwrite: true);
    }

    public void Dispose()
    {
        timer.Stop();
        lifetime.Cancel();
        feed.Dispose();
        lifetime.Dispose();
        payda.ChatChanged -= Sync;
        payda.Changed -= Sync;
    }
}

sealed class VirtualCameraPage : StackPanel
{
    readonly VirtualCameraController camera;
    readonly PaydaService payda;
    readonly StackPanel content = new();
    readonly TextBlock status = Ui.Caption("", wrap: true);
    readonly MediaElement preview = new()
    {
        Width = 144, Height = 256, LoadedBehavior = MediaState.Manual,
        UnloadedBehavior = MediaState.Stop, IsMuted = true, HorizontalAlignment = HorizontalAlignment.Left
    };
    readonly Button cancel;
    bool rendered, ready, installed, busy, reconnecting;
    string? accounts;
    string? current;
    bool auto;

    public VirtualCameraPage(VirtualCameraController camera, PaydaService payda)
    {
        this.camera = camera;
        this.payda = payda;
        Margin = new Thickness(28);
        Children.Add(Ui.Title("Sanal Kamera"));
        var profile = ToolboxCatalog.Shared.VirtualCamera;
        Children.Add(Ui.Caption(profile.Summary));
        ToolTipService.SetToolTip(Children[1], profile.Details);
        Children.Add(content);
        Children.Add(status);
        cancel = Ui.Button("İptal", camera.Cancel);
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(cancel);
        preview.MediaEnded += (_, _) => { preview.Position = TimeSpan.Zero; preview.Play(); };
        Loaded += (_, _) => { camera.Changed += Render; payda.Changed += Render; Render(); };
        Unloaded += (_, _) => { camera.Changed -= Render; payda.Changed -= Render; preview.Stop(); rendered = false; };
    }

    void Render()
    {
        status.Text = camera.Status;
        cancel.Visibility = camera.Busy && camera.Installed ? Visibility.Visible : Visibility.Collapsed;
        var config = payda.Config;
        var snapshot = config is null ? null : JsonSerializer.Serialize(config.Accounts.Select(a => new[] { a, camera.Video(camera.Key(config.Id, a)) }));
        if (rendered && ready == camera.Ready && installed == camera.Installed && busy == camera.Busy &&
            accounts == snapshot && current == camera.Active && auto == camera.Automatic && reconnecting == camera.Reconnecting) return;
        (rendered, ready, installed, busy, accounts, current) = (true, camera.Ready, camera.Installed, camera.Busy, snapshot, camera.Active);
        auto = camera.Automatic;
        reconnecting = camera.Reconnecting;
        content.Children.Clear();
        if (!ready)
        {
            if (!installed)
            {
                if (!busy) content.Children.Add(Ui.Button("Kur", () => _ = camera.InstallAsync(), primary: true));
                else content.Children.Add(new ProgressBar { Height = 4, IsIndeterminate = true });
            }
            else if (reconnecting)
            {
                content.Children.Add(Ui.Caption("Kamera bağlantısı kontrol ediliyor…"));
                content.Children.Add(new ProgressBar { Height = 4, IsIndeterminate = true });
            }
            else
            {
                content.Children.Add(Ui.Text("Kamerayı bir kez bağla", 14, FontWeights.SemiBold, wrap: true));
                content.Children.Add(Ui.Caption("Kamera ayarlarını açtığında Gözcü kaynak adresini otomatik kopyalar. Bağlantı kurulunca pencere kendiliğinden gizlenir.", wrap: true));
                content.Children.Add(Ui.Button("Kamera Ayarlarını Aç", camera.OpenConnectionSettings, primary: true));
                if (camera.NeedsVideoTools && !busy)
                    content.Children.Add(Ui.Button("Kamera Test Bileşenini Kur", () => _ = camera.InstallAsync()));
                var details = new StackPanel();
                var steps = ToolboxCatalog.Shared.VirtualCamera.Steps;
                for (int index = 0; index < steps.Length; index++)
                {
                    details.Children.Add(Ui.Text($"{index + 1}. {steps[index].Title}", 13, FontWeights.SemiBold));
                    details.Children.Add(Ui.Caption(steps[index].Windows, wrap: true));
                }
                details.Children.Add(new TextBox { Text = camera.Address, IsReadOnly = true });
                content.Children.Add(new System.Windows.Controls.Expander { Header = "Bağlantı adımları", Content = details });
            }
            return;
        }

        content.Children.Add(Ui.Text("Kamera hazır", color: Ui.Green));
        content.Children.Add(new System.Windows.Controls.Expander
        {
            Header = "Görüşme uygulaması kamerayı görmüyor",
            Content = Ui.Column(6,
                Ui.Caption("Ayarlar → Gizlilik ve güvenlik → Kamera. Kamera erişimini aç. Görüşme uygulaman masaüstü uygulamasıysa masaüstü uygulamalarının kamera erişimini aç. Ardından görüşme uygulamasında dikey sanal kamerayı seç.", wrap: true),
                Ui.Button("Windows Kamera İzinlerini Aç", () =>
                {
                    using var process = Process.Start(new ProcessStartInfo("ms-settings:privacy-webcam") { UseShellExecute = true });
                }))
        });
        var automatic = new CheckBox { Content = "Payda hesabına göre otomatik oynat", IsChecked = camera.Automatic };
        automatic.Checked += (_, _) => camera.SetAutomatic(true);
        automatic.Unchecked += (_, _) => camera.SetAutomatic(false);
        content.Children.Add(automatic);
        if (camera.Active is { } path)
        {
            preview.Source = new Uri(path);
            content.Children.Add(preview);
            preview.Play();
            content.Children.Add(Ui.Button("Durdur", () => camera.Play(null)));
        }
        else
        {
            preview.Stop();
            preview.Source = null;
        }
        if (config is null)
        {
            content.Children.Add(Ui.Caption("Karşılama videosu atamak için Payda’da bir proje seç.", wrap: true));
            return;
        }
        foreach (var account in config.Accounts)
        {
            var key = camera.Key(config.Id, account);
            var video = camera.Video(key);
            var choose = Ui.Button("Video Seç…", () =>
            {
                var dialog = new OpenFileDialog { Filter = "Videolar|*.mp4;*.mov;*.m4v;*.avi;*.mkv;*.webm;*.ts;*.3gp|Tüm dosyalar|*.*" };
                if (dialog.ShowDialog() == true) _ = camera.AssignAsync(key, dialog.FileName);
            });
            choose.IsEnabled = !busy;
            var card = Ui.Column(6, Ui.Title(account), Ui.Caption(video is null ? "Karşılama videosunu buraya bırak" : Path.GetFileName(video), wrap: true), choose);
            if (video is not null) card.Children.Add(Ui.Button("Oynat", () => camera.Play(video)));
            card.AllowDrop = !busy;
            card.Background = Ui.Layer;
            card.Margin = new Thickness(0, 8, 0, 0);
            card.Drop += (_, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } paths) _ = camera.AssignAsync(key, paths[0]);
            };
            content.Children.Add(card);
        }
    }
}
