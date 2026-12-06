using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Gozcu.App;

/// <summary>
/// Ana penceredeki "Engelsiz Erişim" sayfası: durum, Aç / Kapat, siteler, yöntem, şifreli DNS, Windows açılınca başlat,
/// bağlantı sınaması ve Kaldır (her şeyi geri al). Sistem ayarı yalnız kullanıcı bu düğmelere basınca (UAC onayıyla) değişir.
/// </summary>
public sealed class AccessPage : ContentControl
{
    readonly AccessEngine engine = new();
    readonly ContentControl statusHost = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    bool busy;
    string progress = "";
    string message = "";
    bool messageOk = true;
    Dictionary<string, bool>? probes;

    public AccessEngine Engine => engine;
    public string Message => message;

    public AccessPage()
    {
        timer.Tick += (_, _) => { if (!busy) RenderStatus(); };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { RenderStatus(); timer.Start(); }
            else timer.Stop();
        };
        Render();
    }

    static Border Card(UIElement content)
    {
        var box = Ui.Box(content, Ui.Layer, 10, new Thickness(16, 12, 16, 14));
        box.Margin = new Thickness(0, 0, 0, 12);
        return box;
    }

    static Border Section(string title, string? subtitle, params UIElement[] children)
    {
        var column = Ui.Column(4, Ui.Text(title, 15, FontWeights.SemiBold));
        if (subtitle is not null) column.Children.Add(Ui.Caption(subtitle, wrap: true));
        foreach (var child in children) Ui.Add(column, child, 10);
        return Card(column);
    }

    void SetProgress(string text)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => SetProgress(text)); return; }
        progress = text;
        RenderStatus();
    }

    // ---------- Durum ----------

    public void RenderStatus()
    {
        var status = engine.Status();
        var settings = engine.Settings;
        var (label, color) = !status.Supported ? ("Desteklenmiyor", Ui.Red)
            : status.Running ? ("Açık", Ui.Green)
            : status.ServiceExists || status.DnsApplied ? ("Kapalı", Ui.Orange)
            : ("Kapalı", Ui.Secondary);
        var header = Ui.Row(10, Ui.Glyph("", 18, Ui.Purple), Ui.Text("Engelsiz Erişim", 17, FontWeights.SemiBold), Ui.Pill(label, color, Ui.Wash(color, 0x22)));
        var column = Ui.Column(4, header);
        Ui.Add(column, Ui.Caption("Türkiye’de engellenen Discord ve Roblox’u (ve eklediğin siteleri) açar. VPN değildir: IP adresin ve ülken değişmez. " +
                                  "Yalnız listedeki sitelere giden bağlantıların ilk paketleri, engeli uygulayan ağ cihazının (DPI) tanıyamayacağı biçime getirilir; diğer trafiğe dokunulmaz.", wrap: true), 6);

        var details = new List<string>();
        if (status.Running) details.Add("Yöntem: " + (AccessCatalog.Strategy(settings.WorkingStrategy)?.Title ?? "—"));
        details.Add(status.DnsApplied ? "Şifreli DNS açık (Cloudflare)" : "DNS: senin ayarın");
        if (status.ServiceExists) details.Add(status.AutoStart ? "Windows açılınca başlar" : "Windows açılınca başlamaz");
        if (!status.Running && status.DnsApplied) details.Add("motor durmuş; Aç’a bas ya da Kapat ile DNS’i geri al");
        Ui.Add(column, Ui.Text(string.Join(" · ", details), 12.5, color: Ui.Secondary, wrap: true), 8);

        var buttons = Ui.Row(8);
        var on = Ui.Button(status.Running ? "Yeniden ayarla" : "Aç", () => _ = TurnOnAsync(), primary: !status.Running,
            tip: status.Running ? "Site listesi ya da yöntem değiştiyse yeniden uygular." : null);
        on.IsEnabled = !busy && status.Supported;
        Ui.Add(buttons, on, 0);
        if (status.Running || status.DnsApplied || status.ServiceExists)
        {
            var off = Ui.Button("Kapat", () => _ = TurnOffAsync());
            off.IsEnabled = !busy;
            Ui.Add(buttons, off, 8);
        }
        Ui.Add(column, buttons, 10);

        if (busy && progress.Length > 0) Ui.Add(column, Ui.Text(progress, 12.5, color: Ui.Purple, wrap: true), 8);
        else if (message.Length > 0) Ui.Add(column, Ui.Text(message, 12.5, color: messageOk ? Ui.Green : Ui.Orange, wrap: true), 8);
        if (!busy && probes is { Count: > 0 })
        {
            var line = string.Join("   ", probes.Select(p => $"{(p.Key == "internet" ? "İnternet" : p.Key)} {(p.Value ? "✓" : "✗")}"));
            Ui.Add(column, Ui.Caption("Son sınama: " + line, wrap: true), 4);
        }
        if (status.OtherTool is { } other)
            Ui.Add(column, Ui.Text($"{other} çalışıyor: iki DPI aracı birlikte çalışmaz, önce onu kapat.", 12.5, color: Ui.Orange, wrap: true), 8);
        if (!status.Supported)
            Ui.Add(column, Ui.Text("ARM işlemcili Windows’ta çalışmaz (WinDivert sürücüsünün imzalı ARM sürümü yok).", 12.5, color: Ui.Red, wrap: true), 8);
        Ui.Add(column, Ui.Caption("Aç, Kapat ve Kaldır Windows’tan yönetici izni (UAC) ister: motor ağ paketlerini işlemek için WinDivert sürücüsünü ve bir Windows hizmetini kullanır, " +
                                  "şifreli DNS bağdaştırıcı ayarını değiştirir. Sen bu düğmelere basmadan hiçbir sistem ayarı değişmez; Kapat eski DNS’ini aynen geri koyar.", wrap: true), 10);
        Ui.Add(column, Ui.Caption("Windows Defender bu motoru (WinDivert) bazen yanlışlıkla engeller — bilinen bir yanlış alarm, içinde zararlı bir şey yok. " +
                                  "Açarsan yalnız Gözcü’nün Engelsiz Erişim klasörü Defender taramasından hariç tutulur (başka hiçbir yer; Defender kapatılmaz) ve motor resmî sürümden SHA-256 ile doğrulanır. " +
                                  "Kapat ve Kaldır bu istisnayı siler.", wrap: true), 6);
        statusHost.Content = Card(column);
    }

    // ---------- Sayfa ----------

    public void Render()
    {
        var settings = engine.Settings;
        var page = new StackPanel();
        (statusHost.Parent as Panel)?.Children.Remove(statusHost);
        page.Children.Add(statusHost);
        RenderStatus();

        var pendingNote = Ui.Text("", 12, color: Ui.Orange, wrap: true);
        void Changed()
        {
            engine.SaveSettings();
            if (engine.Status().Running) pendingNote.Text = "Değişiklik motora “Yeniden ayarla” ile uygulanır.";
        }

        var extras = new StackPanel();
        foreach (var domain in settings.ExtraDomains.ToList())
        {
            var row = new DockPanel();
            var remove = Ui.Button("Çıkar", () => { settings.ExtraDomains.Remove(domain); Changed(); Render(); }, small: true);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var name = Ui.Text(domain, 13);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);
            Ui.Add(extras, row, 6);
        }
        var input = new TextBox { Width = 260, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "ör. ornek.com (alt alan adları da kapsanır)" };
        var inputError = Ui.Text("", 12, color: Ui.Red);
        var add = Ui.Button("Ekle", () =>
        {
            if (AccessCatalog.NormalizeDomain(input.Text) is not { } domain) { inputError.Text = "Geçerli bir alan adı yaz (ör. ornek.com)."; return; }
            if (!settings.ExtraDomains.Contains(domain)) settings.ExtraDomains.Add(domain);
            Changed();
            Render();
        }, small: true);
        page.Children.Add(Section("Siteler",
            "Windows’ta motor uygulamaya göre değil, alan adına göre çalışır: listedeki sitelere her uygulamadan (Discord, Roblox, tarayıcı) ulaşılır.",
            Ui.Check("Discord (uygulama, tarayıcı ve sesli sohbet)", settings.Discord, v => { settings.Discord = v; Changed(); }),
            Ui.Check("Roblox", settings.Roblox, v => { settings.Roblox = v; Changed(); }),
            extras,
            Ui.Row(8, input, add, inputError),
            pendingNote));

        var titles = new List<string> { "Otomatik (önerilen)" };
        titles.AddRange(AccessCatalog.Strategies.Select(s => s.Title));
        var current = AccessCatalog.Strategy(settings.Strategy)?.Title ?? titles[0];
        var method = Ui.Combo(titles, current, title =>
        {
            settings.Strategy = AccessCatalog.Strategies.FirstOrDefault(s => s.Title == title)?.Id ?? AccessCatalog.Automatic;
            Changed();
        }, 280);
        var startup = Ui.Check("Windows açılınca başlat", settings.StartWithWindows, v => _ = SetStartWithWindowsAsync(v));
        page.Children.Add(Section("Ayarlar", null,
            Ui.Row(8, Ui.Caption("Yöntem"), method),
            Ui.Caption("Otomatik: yöntemleri sırayla dener ve Discord ile Roblox’a gerçekten ulaşılan ilkini seçer. Açılmazsa internet sağlayıcını seç.", wrap: true),
            Ui.Check("Şifreli DNS (Cloudflare 1.1.1.1)", settings.EncryptedDns, v => { settings.EncryptedDns = v; Changed(); }),
            Ui.Caption("Operatör DNS’i engelli adresleri yanlış yere yönlendirir; şifreli DNS bunu aşar. Kapat’a basınca eski DNS ayarın geri gelir. " +
                       "Şirket ağında iç DNS kullanılıyorsa kapatabilirsin.", wrap: true),
            startup,
            Ui.Caption("Açıkken bilgisayar yeniden başlayınca motor kendiliğinden çalışır (Gözcü açılmasa da).", wrap: true)));

        var probeButton = Ui.Button("Bağlantıyı sına", () => _ = ProbeNowAsync(), small: true);
        page.Children.Add(Section("Bağlantı sınaması", "Discord ve Roblox’a bu bilgisayardan gerçekten ulaşılıyor mu (yalnız bağlantı kurulur, bir şey gönderilmez).",
            probeButton,
            Ui.Caption("Discord sesli sohbet (UDP) buradan sınanamaz; bir ses kanalına girerek dene.", wrap: true)));

        var uninstall = Ui.Button("Kaldır (her şeyi geri al)", () =>
        {
            var owner = Window.GetWindow(this);
            const string question = "Engelsiz Erişim kaldırılsın mı?\n\nHizmet ve WinDivert sürücüsü silinir, DNS ayarın eski hâline döner, indirilen motor ve bu sayfanın ayarları silinir.";
            var answer = owner is null ? MessageBox.Show(question, "Gözcü", MessageBoxButton.YesNo, MessageBoxImage.Question)
                : MessageBox.Show(owner, question, "Gözcü", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes) _ = UninstallAsync();
        }, small: true);
        uninstall.IsEnabled = !busy;
        page.Children.Add(Section("Kaldır", "Hizmeti ve WinDivert sürücüsünü siler, DNS’i eski hâline getirir, indirilen motoru ve bu sayfanın ayarlarını siler.", uninstall));

        page.Children.Add(Ui.Caption(
            $"Motor: zapret {AccessCatalog.Version} (github.com/bol-van/zapret, açık kaynak, MIT) + WinDivert. İlk Aç’ta GitHub’daki resmî sürümden " +
            $"doğrudan {AccessEngine.InstallDir} klasörüne indirilir ve SHA-256 ile doğrulanır (kullanıcı klasörüne indirilmez). Bilgisayarındaki hiçbir kişisel veri bir yere gönderilmez. " +
            "Windows Defender yalnız bu klasör için hariç tutulur (Aç’ta eklenir, Kapat/Kaldır’da silinir). Başka bir güvenlik yazılımı (ör. Kaspersky) " +
            "WinDivert’i engellerse bu klasöre elle izin ver; aynı anda başka bir DPI aracı (GoodbyeDPI, zapret) çalıştırma.", wrap: true));
        Content = page;
    }

    // ---------- İşlemler (düğmeler ve sınama aynı yolu kullanır) ----------

    AccessResult Finish(AccessResult result)
    {
        message = result.Message;
        messageOk = result.Ok;
        if (result.Probes.Count > 0) probes = result.Probes;
        return result;
    }

    async Task<AccessResult> Guard(Func<Task<AccessResult>> work)
    {
        if (busy) { Render(); return AccessResult.Fail("Başka bir işlem sürüyor."); }
        busy = true;
        message = "";
        RenderStatus();
        try { return Finish(await work()); }
        catch (Exception e)
        {
            Log.Write("erişim sayfası: " + e);
            return Finish(AccessResult.Fail("Beklenmeyen hata: " + e.Message));
        }
        finally
        {
            busy = false;
            progress = "";
            Render();
        }
    }

    public Task<AccessResult> TurnOnAsync() => Guard(async () =>
    {
        if (!AccessEngine.Supported) return AccessResult.Fail("ARM işlemcili Windows’ta çalışmaz (WinDivert sürücüsünün imzalı ARM sürümü yok).");
        // İndirme yönetici adımına taşındı: motor doğrudan Program Files'a (Defender istisnalı klasöre) iner, kullanıcı alanına değil.
        SetProgress("Windows yönetici izni istiyor (UAC). İzin verince Defender’da yalnız bu klasör hariç tutulur, motor oraya indirilip doğrulanır ve uygun yöntem aranır; en çok 2–3 dakika sürebilir…");
        return await engine.AdminAsync("ac");
    });

    public Task<AccessResult> TurnOffAsync() => Guard(async () =>
    {
        SetProgress("Kapatılıyor (yönetici izni gerekir)…");
        return await engine.AdminAsync("kapat");
    });

    public Task<AccessResult> UninstallAsync() => Guard(async () =>
    {
        SetProgress("Geri alınıyor…");
        var result = await engine.UninstallAsync();
        probes = null;
        return result;
    });

    public Task<AccessResult> SetStartWithWindowsAsync(bool enabled) => Guard(async () =>
    {
        var settings = engine.Settings;
        var previous = settings.StartWithWindows;
        settings.StartWithWindows = enabled;
        engine.SaveSettings();
        if (!engine.Status().ServiceExists) return new AccessResult { Ok = true, Message = "Kaydedildi; bir sonraki Aç’ta uygulanır." };
        SetProgress("Başlangıç ayarı değiştiriliyor (yönetici izni gerekir)…");
        var result = await engine.AdminAsync("baslangic");
        if (!result.Ok)
        {
            engine.Settings.StartWithWindows = previous;
            engine.SaveSettings();
        }
        return result;
    });

    public Task<AccessResult> ProbeNowAsync() => Guard(async () =>
    {
        SetProgress("Sınanıyor…");
        var result = await AccessEngine.ProbeAsync(engine.Settings);
        var ok = result.Where(p => p.Key != "internet").All(p => p.Value);
        return new AccessResult { Ok = ok, Probes = result, Message = ok ? "Listedeki sitelere ulaşılıyor." : "Bazı sitelere ulaşılamıyor: " + AccessEngine.Describe(result) };
    });
}
