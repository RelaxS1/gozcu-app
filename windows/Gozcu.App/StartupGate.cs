using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gozcu.App;

/// <summary>Gözcü hazır olana kadar araçlar, Payda ve sistem dinleyicileri oluşturulmaz.</summary>
sealed class StartupGate : Window
{
    readonly Updater updater;
    readonly Action openTools;
    readonly Action exitApp;
    readonly Func<IReadOnlyList<Requirement>> readRequirements;
    readonly Func<string, bool>? autoInstall;
    /// <summary>Oturum açılışında ya da güncellemeden sonra (--tray) açıldı: kullanıcıya iş düşmedikçe pencere görünmez.</summary>
    readonly bool quiet;
    /// <summary>Sessiz açılışta internet henüz gelmemiş olabilir: pencere açmadan önce bu aralıkla yeniden denenir.</summary>
    readonly TimeSpan quietRetry;
    int quietTries;
    readonly CancellationTokenSource lifetime = new();
    readonly TextBlock releaseStatus = Ui.Caption("Sürüm denetleniyor…", wrap: true);
    readonly TextBlock updateError = Ui.Caption("", wrap: true);
    readonly StackPanel permissionRows = Ui.Column(8);
    readonly Button update;
    readonly Button retry;
    bool checking;
    bool recheckOnReturn;
    bool finished;

    public StartupGate(Updater updater, Action openTools,
        Func<IReadOnlyList<Requirement>>? readRequirements = null, Action? exitApp = null, Func<string, bool>? autoInstall = null,
        bool quiet = false, TimeSpan? quietRetry = null)
    {
        this.quiet = quiet;
        this.quietRetry = quietRetry ?? TimeSpan.FromSeconds(20);
        this.autoInstall = autoInstall;
        this.updater = updater;
        this.openTools = openTools;
        this.exitApp = exitApp ?? (() => Application.Current.Shutdown());
        this.readRequirements = readRequirements ?? (() => Requirements.All(fresh: true));
        Title = "Gözcü";
        Width = 560;
        MinWidth = 360;
        MaxHeight = SystemParameters.WorkArea.Height;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Application.Current.TryFindResource("GozcuIcon") is ImageSource icon) Icon = icon;

        update = Ui.Button("Güncelle", () => _ = InstallAsync(), primary: true);
        retry = Ui.Button("Yeniden denetle", () => _ = VerifyAsync());
        var quit = Ui.Button("Çık", Close);
        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border
            {
                Padding = new Thickness(26),
                Background = ToolboxPresentation.Canvas,
                Child = Ui.Column(14, Ui.Text("Açılış denetimi", 22, FontWeights.Bold, ToolboxPresentation.Text),
                    Ui.Text("Gözcü’yü açmak için güncel sürüm ve gerekli izinler doğrulanmalı.", color: ToolboxPresentation.Secondary, wrap: true),
                    Ui.Box(Ui.Column(5, Ui.Text("Güncelleme", weight: FontWeights.SemiBold), releaseStatus, updateError)),
                    permissionRows, Ui.Row(8, update, retry, quit)),
            },
        };
        Activated += (_, _) =>
        {
            if (!recheckOnReturn || checking || updater.Busy) return;
            recheckOnReturn = false;
            _ = VerifyAsync();
        };
        updater.Changed += RenderActions;
        RenderActions();
    }

    public void Present()
    {
        if (finished) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public async Task VerifyAsync()
    {
        if (finished || checking || updater.Busy) return;
        checking = true;
        var token = lifetime.Token;
        releaseStatus.Text = "Sürüm denetleniyor…";
        updateError.Text = "";
        RenderActions();
        _ = PresentIfSlowAsync(token);
        try
        {
            // Pahalı süreç taraması WPF'i bekletmez ve sürüm isteğiyle aynı anda çalışır.
            var version = updater.CheckAsync(token);
            var permissions = Task.Run(readRequirements, token);
            await Task.WhenAll(version, permissions);
            token.ThrowIfCancellationRequested();

            var requirements = (await permissions).Where(r => r.RequiredAtLaunch).ToArray();
            if (updater.VersionVerified && updater.Available is null && requirements.All(r => r.Ok))
            {
                finished = true;
                Close();
                openTools();
                return;
            }

            releaseStatus.Text = updater.Available is { } required
                ? $"Gözcü’yü açmak için {required.Version} sürümüne güncelle."
                : await version;
            RenderPermissions(requirements);
            if (quiet && !IsVisible && !updater.VersionVerified && requirements.All(r => r.Ok) && quietTries++ < 15)
            {
                _ = RetryQuietlyAsync(token);
                return;
            }
            // Güncelleme zorunlu: düğmeye basılması beklenmez. Aynı sürüm kurulamadıysa düğme kalır.
            if (updater.Available is { } next && autoInstall?.Invoke(next.Version) == true)
            {
                releaseStatus.Text = $"Gözcü {next.Version} sürümüne kendiliğinden güncelleniyor. Birazdan yeniden açılacak.";
                if (!quiet) Present();
                await InstallAsync();
                if (updateError.Text.Length > 0) Present();   // kurulamadı: düğme kalır
                return;
            }
            Present();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Write("açılış denetimi: " + error.GetType().Name);
            releaseStatus.Text = "Açılış denetimi tamamlanamadı. Biraz sonra tekrar denetle.";
            Present();
        }
        finally
        {
            checking = false;
            if (!finished) RenderActions();
        }
    }

    async Task RetryQuietlyAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(quietRetry, token);
            await VerifyAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    async Task PresentIfSlowAsync(CancellationToken token)
    {
        if (quiet) return;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(650), token);
            if (checking && !finished && !IsVisible) Present();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void RenderPermissions(IEnumerable<Requirement> requirements)
    {
        permissionRows.Children.Clear();
        foreach (var requirement in requirements)
        {
            var label = requirement.Ok ? "Hazır" : "Gerekli";
            var heading = Ui.Text($"{requirement.Title} · {label}", weight: FontWeights.SemiBold, wrap: true);
            var row = Ui.Column(5, heading, Ui.Caption(requirement.Purpose, wrap: true));
            if (!requirement.Ok)
                Ui.Add(row, Ui.Button(requirement.FixLabel, () => Fix(requirement)), 5);
            Ui.Add(permissionRows, Ui.Box(row), 8);
        }
    }

    void Fix(Requirement requirement)
    {
        // Sistem Ayarları'ndan dönünce denetle. Kayıt burada değiştiyse beklemeden denetle.
        recheckOnReturn = true;
        try { requirement.Fix(); }
        catch (Exception error)
        {
            Log.Write("açılış izni: " + error.GetType().Name);
            updateError.Text = "Ayar açılamadı. Windows Ayarları’ndan düzenleyip yeniden denetle.";
            return;
        }
    }

    async Task InstallAsync()
    {
        updateError.Text = "";
        if (await updater.InstallAsync(exitApp) is { } problem)
            updateError.Text = problem;
    }

    void RenderActions()
    {
        update.Visibility = updater.Available is null ? Visibility.Collapsed : Visibility.Visible;
        update.Content = updater.Busy ? "Güncelleniyor…" : "Güncelle";
        update.IsEnabled = !checking && !updater.Busy;
        retry.IsEnabled = !checking && !updater.Busy;
        permissionRows.IsEnabled = !checking && !updater.Busy;
    }

    protected override void OnClosed(EventArgs e)
    {
        updater.Changed -= RenderActions;
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
        if (finished) return;
        finished = true;
        exitApp();
    }
}
