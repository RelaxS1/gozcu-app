using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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

/// <summary>Ana pencerenin kabuktan istedikleri (önizlemede tepsisiz, kancasız bir yer tutucu kullanılır).</summary>
public interface IShellHost
{
    Dictionary<string, string> SeenWindows { get; }
    bool Exiting { get; }
    Updater Updater { get; }
    void UpdateCard();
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
    public void UpdateCard() { }
    public void ResetCardPlace() { }
    public void OpenVoice() { }
    public void InstallUpdate() { }
    public string? ApplySentence(bool enabled, Shortcut? shortcut) { ActiveSentenceShortcut = enabled ? shortcut : null; return null; }
    public Shortcut? ActiveSentenceShortcut { get; private set; } = Shortcut.Default;
}

/// <summary>Ana pencere: Payda (giriş, proje, hesap eşleme, kart ayarları, metinler, hatırlatma, ses), Hazır Yanıtlar, Genel.</summary>
public sealed class MainWindow : Window
{
    readonly PaydaService service;
    readonly RepliesStore replies;
    readonly IShellHost shell;
    readonly ContentControl paydaHost = new(), repliesHost = new(), sentenceHost = new(), generalHost = new();
    /// <summary>Mac'teki gibi solda araç listesi; sağda seçili sayfa.</summary>
    readonly List<(string Title, string Glyph, UIElement Page, Button Row)> pages = new();
    readonly ContentControl pageHost = new();
    readonly StackPanel nav = new();
    int selected;
    /// <summary>Sekmelerin üstünde: yeni sürüm varken turuncu "Güncelle" şeridi.</summary>
    readonly ContentControl updateHost = new();
    readonly ContentControl permissionsHost = new();

    public MainWindow(PaydaService service, RepliesStore replies, IShellHost shell)
    {
        this.service = service;
        this.replies = replies;
        this.shell = shell;
        Title = "Gözcü";
        Width = 940;
        Height = 700;
        MinWidth = 760;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Application.Current?.Resources["GozcuIcon"] is ImageSource icon) Icon = icon;
        // Sahip: "görsel arayüzü Mac'teki hâline benzet" → Mac Gözcü gibi solda marka + ARAÇLAR listesi, sağda sayfa.
        AddPage("Başlangıç", "\uE80F", Scroll(BuildHome()), Brushes.SlateGray);
        AddPage("Görev Yöneticisi", "\uE9D9", Scroll(new TasksPage()), Brushes.DodgerBlue);
        AddPage("Ekran Çeviri", "\uF2B7", Scroll(new EkranCeviriPage()), Brushes.MediumSlateBlue);
        AddPage("Video Kırpıcı", "\uE714", Scroll(new VideoPage()), Brushes.Crimson);
        AddPage("Hazır Yanıtlar", "\uE8BD", Scroll(repliesHost), Brushes.ForestGreen);
        AddPage("OtoTıklayıcı", "\uE962", Scroll(new RepeaterPage(Repeater.Shared)), Brushes.DarkOrange);
        AddPage("Engelsiz Erişim", "\uE785", Scroll(new AccessPage()), Brushes.DarkCyan);
        AddPage("Payda", "\uE716", Scroll(paydaHost));
        AddPage("Noktalama düzeltici", "\uE8D2", Scroll(sentenceHost));
        AddPage("Genel", "\uE713", Scroll(generalHost));
        AddPage("İzinler", "\uE72E", Scroll(permissionsHost));
        var brandIcon = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
            Child = new Image { Source = Icon, Width = 34, Height = 34 },
        };
        var brand = Ui.Row(10, brandIcon, Ui.Column(0, Ui.Text("Gözcü", 17, FontWeights.Bold), Ui.Caption("Windows araç kutusu")));
        brand.Margin = new Thickness(6, 18, 6, 18);
        var toolsHeader = Ui.Text("ARAÇLAR", 10.5, FontWeights.SemiBold, Ui.Tertiary);
        toolsHeader.Margin = new Thickness(10, 0, 0, 6);
        var sidebarContent = new DockPanel();
        DockPanel.SetDock(brand, Dock.Top);
        DockPanel.SetDock(toolsHeader, Dock.Top);
        sidebarContent.Children.Add(brand);
        sidebarContent.Children.Add(toolsHeader);
        var version = Ui.Caption($"Sürüm {Updater.CurrentVersion}");
        version.Margin = new Thickness(10, 0, 0, 4);
        DockPanel.SetDock(version, Dock.Bottom);
        sidebarContent.Children.Add(version);
        sidebarContent.Children.Add(new ScrollViewer
        {
            Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        var sidebar = new Border
        {
            Width = 224, Padding = new Thickness(12, 0, 12, 12), Child = sidebarContent,
            Background = Ui.Layer, BorderBrush = Ui.Stroke, BorderThickness = new Thickness(0, 0, 1, 0),
        };
        var right = new DockPanel();
        DockPanel.SetDock(updateHost, Dock.Top);
        right.Children.Add(updateHost);
        right.Children.Add(pageHost);
        var root = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        root.Children.Add(right);
        Content = root;
        ShowTab(0);
        service.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible && !IsKeyboardFocusWithin) RenderPayda(); });
        replies.Changed += () => Dispatcher.BeginInvoke(RenderReplies);
        Activated += (_, _) => { RenderPayda(); RenderGeneral(); Requirements.Invalidate(); RenderUpdate(); RenderPermissions(); };
        RenderPayda();
        RenderReplies();
        RenderSentence();
        RenderGeneral();
        RenderUpdate();
        RenderPermissions();
    }

    static Border ToolIcon(string glyph, Brush tint, double size)
    {
        var icon = Ui.Glyph(glyph, size * .45, Brushes.White);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .24), Background = tint, Child = icon };
    }

    UIElement BuildHome()
    {
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var (title, glyph, tint, description) in new (string, string, Brush, string)[]
        {
            ("Görev Yöneticisi", "\uE9D9", Brushes.DodgerBlue, "Çalışan uygulamaları, kaynak kullanımını ve başlangıç öğelerini gör."),
            ("Ekran Çeviri", "\uF2B7", Brushes.MediumSlateBlue, "Ekrandan bölge seç, çeviriyi aynı yerde gör."),
            ("Video Kırpıcı", "\uE714", Brushes.Crimson, "Videoları ekle, önizle, kırp, böl ve dışa aktar."),
            ("Hazır Yanıtlar", "\uE8BD", Brushes.ForestGreen, "Kısaltmalarını yaz, yanıtların yerlerine gelsin."),
            ("OtoTıklayıcı", "\uE962", Brushes.DarkOrange, "Tetik tuşunu ve tekrarlanacak girişi seç."),
            ("Engelsiz Erişim", "\uE785", Brushes.DarkCyan, "Discord, Roblox ve şifreli DNS ayarlarını yönet."),
        })
        {
            var icon = ToolIcon(glyph, tint, 42);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            var card = Ui.Button(Ui.Column(8, icon, Ui.Text(title, 14, FontWeights.SemiBold, wrap: true),
                Ui.Caption(description, wrap: true)), () => ShowPage(title));
            card.Margin = new Thickness(0, 0, 12, 12);
            card.Padding = new Thickness(14);
            card.MinHeight = 132;
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            card.VerticalContentAlignment = VerticalAlignment.Top;
            card.Background = Brushes.Transparent;
            card.BorderBrush = Ui.Stroke;
            card.BorderThickness = new Thickness(1);
            cards.Children.Add(card);
        }
        cards.SizeChanged += (_, _) => cards.Columns = cards.ActualWidth >= 660 ? 3 : 2;
        return Ui.Column(16, Ui.Text("Gözcü", 28, FontWeights.Bold), cards);
    }

    void AddPage(string title, string glyph, UIElement page, Brush? tint = null)
    {
        var index = pages.Count;
        var row = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 2), BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, Content = Ui.Row(10, ToolIcon(glyph, tint ?? Brushes.SlateGray, 24), Ui.Text(title, 13.5)),
        };
        row.Click += (_, _) => ShowTab(index);
        pages.Add((title, glyph, page, row));
        nav.Children.Add(row);
    }

    /// <summary>Başlığa göre sayfa (sıra değişse de: ör. "Payda", "İzinler").</summary>
    public void ShowPage(string title)
    {
        var index = pages.FindIndex(p => p.Title == title);
        if (index >= 0) ShowTab(index);
    }

    public void ShowTab(int index)
    {
        if (index < 0 || index >= pages.Count) return;
        selected = index;
        pageHost.Content = pages[index].Page;
        for (var i = 0; i < pages.Count; i++)
        {
            var on = i == index;
            pages[i].Row.Background = on ? Ui.PurpleWash : Brushes.Transparent;
            pages[i].Row.Content = Ui.Row(10, Ui.Glyph(pages[i].Glyph, 15, on ? Ui.Purple : null),
                Ui.Text(pages[i].Title, 13.5, on ? FontWeights.SemiBold : FontWeights.Normal, on ? Ui.Purple : null));
        }
    }

    /// <summary>Sahip: güncelleme gelince görünür uyarı düğmesi (balon kaybolup gidiyordu).</summary>
    public void RenderUpdate()
    {
        var stack = new StackPanel();
        if (UpdateBanner() is { } banner) stack.Children.Add(banner);
        // Sahip: gerekli izin/ayar eksikse Güncelle'nin olduğu yerde "Gözcü'ye şu izni ver" uyarısı.
        foreach (var need in Requirements.Missing())
        {
            var text = Ui.Column(1, Ui.Text("Gözcü için gerekli: " + need.Title, 13, FontWeights.SemiBold, Brushes.White),
                Ui.Text(need.Purpose, 12, color: Brushes.White, wrap: true));
            var fix = Ui.Button(Ui.Text(need.FixLabel, 12.5, FontWeights.Bold, Ui.Red), () => { need.Fix(); Requirements.Invalidate(); RenderUpdate(); RenderPermissions(); }, small: true);
            fix.Background = Brushes.White;
            fix.BorderBrush = Brushes.White;
            fix.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel();
            DockPanel.SetDock(fix, Dock.Right);
            row.Children.Add(fix);
            row.Children.Add(text);
            stack.Children.Add(new Border { Background = Ui.Red, CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 8, 10, 8), Margin = new Thickness(12, 10, 12, 0), Child = row });
        }
        updateHost.Content = stack.Children.Count == 0 ? null : stack;
    }

    /// <summary>Mac'teki İzinler sayfasının karşılığı: tamam olanlar da görünür.</summary>
    public void RenderPermissions()
    {
        var page = new StackPanel();
        page.Children.Add(Section("İzinler", "Windows'ta Mac'teki gibi Erişilebilirlik ya da Ekran Kaydı izni gerekmez: Gözcü sohbeti Windows'un erişilebilirlik arabirimiyle izinsiz okur. Tam çalışması için gerekenler:"));
        foreach (var need in Requirements.All())
        {
            var mark = Ui.Text(need.Ok ? "✓" : "!", 15, FontWeights.Bold, need.Ok ? Ui.Green : Ui.Red);
            mark.Width = 22;
            var info = Ui.Column(1, Ui.Text(need.Title, 13.5, FontWeights.SemiBold), Ui.Caption(need.Purpose, wrap: true));
            var row = new DockPanel();
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            if (!need.Ok)
            {
                var fix = Ui.Button(need.FixLabel, () => { need.Fix(); Requirements.Invalidate(); RenderUpdate(); RenderPermissions(); }, primary: true, small: true);
                DockPanel.SetDock(fix, Dock.Right);
                row.Children.Add(fix);
            }
            row.Children.Add(info);
            var box = Ui.Box(row, Ui.Layer, 10, new Thickness(14, 10, 14, 10));
            box.Margin = new Thickness(0, 0, 0, 8);
            page.Children.Add(box);
        }
        permissionsHost.Content = page;
    }

    Border? UpdateBanner()
    {
        var updater = shell.Updater;
        if (updater.Available is not { } update) return null;
        var text = Ui.Text($"Gözcü {update.Version} hazır — kurulu sürüm {Updater.CurrentVersion}", 13, FontWeights.SemiBold, Brushes.White);
        var button = Ui.Button(Ui.Text(updater.Busy ? "Güncelleniyor…" : "Güncelle", 13, FontWeights.Bold, Ui.Orange), () => shell.InstallUpdate(), small: true);
        button.Background = Brushes.White;
        button.BorderBrush = Brushes.White;
        button.IsEnabled = !updater.Busy;
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(text);
        return new Border { Background = Ui.Orange, CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 8, 10, 8), Margin = new Thickness(12, 10, 12, 0), Child = row };
    }

    static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = new Border { Padding = new Thickness(18, 14, 18, 18), Child = content },
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    static Border Section(string title, string? subtitle, params UIElement[] children)
    {
        var column = Ui.Column(4, Ui.Text(title, 15, FontWeights.SemiBold));
        if (subtitle is not null) column.Children.Add(Ui.Caption(subtitle, wrap: true));
        foreach (var child in children) Ui.Add(column, child, 10);
        var box = Ui.Box(column, Ui.Layer, 10, new Thickness(16, 12, 16, 14));
        box.Margin = new Thickness(0, 0, 0, 12);
        return box;
    }

    // ---------- Payda ----------

    public void RenderPayda()
    {
        var page = new StackPanel();
        if (!service.IsSignedIn)
        {
            var email = new TextBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
            var password = new PasswordBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
            var message = Ui.Text(service.Message, 12, color: Ui.Orange, wrap: true);
            var go = Ui.Button("Giriş yap", async () =>
            {
                if (await service.SignInAsync(email.Text, password.Password)) RenderPayda(); else message.Text = service.Message;
            }, primary: true);
            go.IsDefault = true;
            go.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(Section("Payda’ya giriş", "Payda’daki e-posta ve şifrenle gir. Şifre saklanmaz; oturum bu bilgisayarda Windows şifrelemesiyle durur.",
                Ui.Column(4, Ui.Caption("E-posta"), email), Ui.Column(4, Ui.Caption("Şifre"), password), go, message));
            paydaHost.Content = page;
            return;
        }

        var account = Ui.Row(10, Ui.Text("Giriş: " + (service.Client.SignedInEmail ?? ""), 13),
            Ui.Button("Çıkış yap", () => { service.SignOut(); RenderPayda(); }, small: true));
        var projectBox = Ui.Combo(service.Projects.Select(p => p.Name), service.Projects.FirstOrDefault(p => p.Id == service.Settings.ProjectId).Name,
            name => { var id = service.Projects.First(p => p.Name == name).Id; if (id != service.Settings.ProjectId) _ = service.SelectProjectAsync(id); }, 280);
        page.Children.Add(Section("Payda", service.Config is null ? "Proje seç." : $"Proje: {service.Config.Name} · {service.Config.Accounts.Count} hesap · {service.Config.Banks.Count} banka",
            account, Ui.Row(8, Ui.Caption("Proje"), projectBox)));

        if (service.Config is { } config)
        {
            var mapping = new StackPanel();
            var windows = shell.SeenWindows.ToList();
            if (windows.Count == 0) mapping.Children.Add(Ui.Caption("WhatsApp ya da Ferdium’da bir sohbet aç; pencere burada görünür ve Payda hesabıyla eşlenir.", wrap: true));
            foreach (var (key, label) in windows)
            {
                var current = service.Settings.AccountMap.GetValueOrDefault(key);
                var auto = current is null ? service.AccountFor(new ChatIdentity(key.Split('|')[0], label, AccountTitle(key), IntPtr.Zero, null, null)) : null;
                var options = new List<string> { auto is null ? "— eşlenmedi —" : $"Otomatik: {auto}" };
                options.AddRange(config.Accounts);
                var combo = Ui.Combo(options, current ?? options[0], v => service.MapAccount(key, config.Accounts.Contains(v) ? v : null), 220);
                var row = new DockPanel();
                DockPanel.SetDock(combo, Dock.Right);
                row.Children.Add(combo);
                var name = Ui.Text(label, 13);
                name.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(name);
                Ui.Add(mapping, row, 6);
            }
            page.Children.Add(Section("Hesap eşleme", "Hangi sohbet penceresi hangi Payda hesabı? Ferdium’da servis adı hesap adıyla aynıysa kendiliğinden eşlenir.", mapping));

            var s = service.Settings;
            var minutes = new ComboBox { Width = 90 };
            foreach (var t in new[] { "20:00", "21:00", "22:00", "22:30", "23:00", "23:30", "23:45" }) minutes.Items.Add(t);
            minutes.SelectedItem = $"{s.EndOfDayMinutes / 60:00}:{s.EndOfDayMinutes % 60:00}";
            if (minutes.SelectedItem is null) minutes.SelectedItem = "23:30";
            minutes.SelectionChanged += (_, _) =>
            {
                if (minutes.SelectedItem is string t && TimeSpan.TryParse(t, out var span)) { s.EndOfDayMinutes = (int)span.TotalMinutes; s.Save(); }
            };
            page.Children.Add(Section("Müşteri kartı",
                "Ekranın köşesinde durur, sohbetten çıkınca da kalır; odak çalmaz. Üstündeki çizgiden sürükleyerek taşı (köşeye yaklaşınca oturur, yeri hatırlanır); × o sohbet için gizler.",
                Ui.Row(8, Ui.Check("Müşteri kartını göster", s.ShowCustomerCard, v => { s.ShowCustomerCard = v; s.Save(); shell.UpdateCard(); }),
                    Ui.Button("Sağ üst köşeye al", shell.ResetCardPlace, small: true)),
                Ui.Check("Sohbet listesinde işaretler", s.ShowListBadges, v => { s.ShowListBadges = v; s.Save(); }),
                Ui.Caption("Yeşil Müşteri · N (alımı var) · Turuncu Boş yapıyor (görüşüldü, almadı) · Kırmızı ENGELLE / Engelli · Mavi Yeni (Payda’da kaydı yok) · Mor ✎ bugün yazıştın ama Payda’ya girilmedi.", wrap: true),
                Ui.Check("Yazdıklarımdan ipucu topla (banka → IBAN, fiyat → liste, tutar)", s.CollectHints, v => { s.CollectHints = v; s.Save(); }),
                Ui.Check("Canlı yenileme (ekip kayıt girince kart 20 sn içinde tazelenir)", s.LiveRefresh, v => { s.LiveRefresh = v; s.Save(); }),
                Ui.Row(8, Ui.Check("Gün sonu “doldurulmadı” hatırlatması", s.EndOfDay, v => { s.EndOfDay = v; s.Save(); }), minutes),
                Ui.Caption(service.UnfilledPhones.Count == 0 ? "Bugün Payda’ya girilmemiş sohbet yok." : $"Bugün Payda’ya girilmemiş {service.UnfilledPhones.Count} sohbet var.")));

            // Numara yanlış/eksik okunursa: son okumanın maskeli özeti (numaranın yalnız son 2 rakamı) — kopyalayıp gönderilebilir.
            var trace = Ui.Caption(ChatReader.LastTrace, wrap: true);
            page.Children.Add(Section("Okuma tanısı", "Kart numarayı yanlış ya da hiç okumuyorsa: sohbete tıkla, sonra buraya dönüp Kopyala’ya bas ve gönder.",
                trace,
                Ui.Button("Kopyala", () => { try { Clipboard.SetText($"Gözcü {Updater.CurrentVersion} · {ChatReader.LastTrace}"); } catch { } }, small: true)));

            page.Children.Add(Section("Hazır metinler", "Payda’daki ortak metinler (IBAN, fiyat listesi). Kartta Kopyala ile ya da kısayolla kullan.",
                new ImportContent(service, replies, null, compact: true)));

            var reminders = new StackPanel();
            if (service.Reminders.Count == 0) reminders.Children.Add(Ui.Caption("Açık hatırlatman yok. Karttaki saat düğmesinden eklenir; bildirim yalnız sana gelir."));
            foreach (var r in service.Reminders)
            {
                var row = new DockPanel();
                var done = Ui.Button("Tamamlandı", () => _ = service.CompleteReminderAsync(r.Id), small: true);
                DockPanel.SetDock(done, Dock.Right);
                row.Children.Add(done);
                row.Children.Add(Ui.Text($"{r.Note} · {Ui.Ago(r.Due)}" + (r.Account.Length > 0 ? $" · {r.Account}" : "") + (r.Phone.Length > 0 ? " · " + PaydaPhone.Mask(r.Phone) : ""), 13));
                Ui.Add(reminders, row, 6);
            }
            page.Children.Add(Section("Hatırlatmalarım", null, reminders));

            var voice = new StackPanel();
            if (service.VoiceAliases is null) Ui.Add(voice, Ui.Button("Sesleri yükle", () => _ = service.LoadVoicesAsync(), small: true), 0);
            else
            {
                if (service.VoiceStatus.Length > 0) Ui.Add(voice, Ui.Text(service.VoiceStatus, 12, color: Ui.Orange, wrap: true), 0);
                if (service.VoiceAliases.Count > 0)
                {
                    Ui.Add(voice, Ui.Caption("Payda’daki sesler: " + string.Join(", ", service.VoiceAliases)), 0);
                    foreach (var acc in config.Accounts)
                    {
                        var picked = service.VoiceAlias(acc);
                        var combo = Ui.Combo(service.VoiceAliases, picked, a => service.SetVoiceOverride(acc, a), 180);
                        Ui.Add(voice, Ui.Row(8, Ui.Text(acc, 13), combo), 6);
                    }
                }
                Ui.Add(voice, Ui.Button(Ui.IconLabel("", "Ses üret…"), () => shell.OpenVoice(), small: true), 8);
            }
            page.Children.Add(Section("Ses", "Tek ses varsa her hesapta o kullanılır; ses adı hesap adıyla aynıysa hesap kendi sesini alır.", voice));
        }
        if (service.Message.Length > 0) page.Children.Add(Ui.Caption(service.Message, wrap: true));
        paydaHost.Content = page;
    }

    static string AccountTitle(string mapKey)
    {
        var parts = mapKey.Split('|');
        return parts.Length > 1 && parts[1].Length > 0 ? $"Ferdium - {parts[1]} - WhatsApp" : "";
    }

    // ---------- Hazır Yanıtlar ----------

    public void RenderReplies()
    {
        var library = replies.Library;
        var page = new StackPanel();
        if (replies.LoadError.Length > 0) page.Children.Add(Ui.Text(replies.LoadError, 12, color: Ui.Red, wrap: true));
        page.Children.Add(Section("Hazır Yanıtlar", "Kısayolu yaz (ör. /ziraat) → Gözcü onu siler ve metni yapıştırır. Her uygulamada çalışır.",
            Ui.Check("Kısayolları genişlet", library.ExpansionEnabled, v => { library.ExpansionEnabled = v; replies.Save(); }),
            Editor(null)));
        var list = new StackPanel();
        foreach (var reply in library.Replies.OrderBy(r => r.Abbreviation, StringComparer.CurrentCulture))
        {
            var row = new DockPanel();
            var buttons = Ui.Row(6,
                Ui.Check("Açık", reply.Enabled, v => { reply.Enabled = v; replies.Save(); }),
                Ui.Button("Düzenle", () => { repliesHost.Content = Ui.Column(10, Editor(reply), Ui.Button("Listeye dön", RenderReplies, small: true)); }, small: true),
                Ui.Button("Sil", () =>
                {
                    if (MessageBox.Show(this, $"“{reply.DisplayTitle}” silinsin mi?", "Gözcü", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    library.Replies.Remove(reply);
                    replies.Save();
                }, small: true));
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(Ui.Column(0, Ui.Text($"{reply.Abbreviation}  ·  {reply.DisplayTitle}", 13, FontWeights.Medium),
                Ui.Text(reply.Content.Replace('\n', ' '), 11.5, color: Ui.Secondary)));
            Ui.Add(list, row, 8);
        }
        if (library.Replies.Count == 0) list.Children.Add(Ui.Caption("Henüz hazır yanıt yok. Yukarıdan ekle ya da Payda bölümünden metinleri aktar."));
        page.Children.Add(Section($"Yanıtlar ({library.Replies.Count})", null, list));
        var tryBox = new TextBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var tryResult = Ui.Caption("");
        tryBox.TextChanged += (_, _) => tryResult.Text = "→ " + ReplyMatcher.Simulate(tryBox.Text, library.ActiveReplies);
        page.Children.Add(Section("Dene", "Buraya yazdığın genişletilmiş hâliyle aşağıda görünür (gerçek uygulamaya bir şey gönderilmez).", tryBox, tryResult));
        repliesHost.Content = page;
    }

    UIElement Editor(ReadyReply? editing)
    {
        var label = new TextBox { Text = editing?.Label ?? "", Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var abbreviation = new TextBox { Text = editing?.Abbreviation ?? "/", Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var content = new TextBox { Text = editing?.Content ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90, Width = 460, HorizontalAlignment = HorizontalAlignment.Left };
        var message = Ui.Text("", 12, color: Ui.Red);
        var save = Ui.Button(editing is null ? "Ekle" : "Kaydet", () =>
        {
            var candidate = new ReadyReply { Id = editing?.Id ?? Guid.NewGuid(), Label = label.Text.Trim(), Abbreviation = abbreviation.Text.Trim(), Content = content.Text };
            if (replies.Library.Issue(candidate) is { } issue) { message.Text = issue.Message; return; }
            if (editing is null) replies.Library.Replies.Add(candidate);
            else { editing.Label = candidate.Label; editing.Abbreviation = candidate.Abbreviation; editing.Content = candidate.Content; editing.ModifiedAt = DateTimeOffset.Now; }
            replies.Save();
        }, primary: true, small: true);
        var grid = new Ui.FormGrid(90);
        grid.AddRow("Ad", label);
        grid.AddRow("Kısayol", abbreviation);
        grid.AddRow("Metin", content);
        return Ui.Column(6, grid, Ui.Row(10, save, message));
    }

    // ---------- Noktalama düzeltici ----------

    /// <summary>
    /// Mac'teki ⌃V cümle düzeltmenin Windows karşılığı. Kısayolu kullanıcı seçer (kutuya tıklayıp tuşlara basar).
    /// Kayıt sırasında genel kısayol askıya alınır, yoksa basılan tuş kutuya hiç ulaşmaz.
    /// </summary>
    public void RenderSentence()
    {
        var settings = service.Settings;
        var page = new StackPanel();
        var saved = Shortcut.Parse(settings.SentenceFixShortcut) ?? Shortcut.Default;
        Shortcut? pending = saved;
        var status = Ui.Caption("", wrap: true);
        void ShowStatus(string? problem)
        {
            if (problem is not null) { status.Text = problem; status.Foreground = Ui.Red; return; }
            status.Text = shell.ActiveSentenceShortcut is { } active ? $"Çalışıyor: metni seç, {active} tuşlarına bas." : "Kapalı.";
            status.Foreground = shell.ActiveSentenceShortcut is null ? Ui.Secondary : Ui.Green;
        }
        var recorder = new TextBox
        {
            Text = saved.ToString(), IsReadOnly = true, Width = 210, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Kutuya tıkla ve kısayol tuşlarına birlikte bas (ör. Ctrl+Alt+N, Ctrl+Shift+D, F8).",
            IsReadOnlyCaretVisible = false,
        };
        recorder.GotKeyboardFocus += (_, _) => { shell.ApplySentence(false, null); recorder.Text = "Tuşlara bas…"; };
        recorder.LostKeyboardFocus += (_, _) =>
        {
            recorder.Text = (pending ?? saved).ToString();
            ShowStatus(shell.ApplySentence(settings.SentenceFixEnabled, Shortcut.Parse(settings.SentenceFixShortcut)));
        };
        recorder.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key == Key.Escape) { pending = saved; Keyboard.ClearFocus(); return; }
            var mods = Keyboard.Modifiers;
            var candidate = new Shortcut(mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift),
                mods.HasFlag(ModifierKeys.Windows), KeyInterop.VirtualKeyFromKey(key));
            if (candidate.IsValid) { pending = candidate; recorder.Text = candidate.ToString(); }
            else recorder.Text = "Ctrl, Alt ya da Win ile birlikte bas (F tuşları tek başına olur)";
        };
        var save = Ui.Button("Kısayolu kaydet", () =>
        {
            if (pending is not { IsValid: true } chosen) return;
            var problem = shell.ApplySentence(settings.SentenceFixEnabled, chosen);
            if (problem is null) { settings.SentenceFixShortcut = chosen.ToString(); settings.Save(); saved = chosen; }
            else shell.ApplySentence(settings.SentenceFixEnabled, saved);
            recorder.Text = (problem is null ? chosen : saved).ToString();
            ShowStatus(problem);
        }, primary: true, small: true);
        var reset = Ui.Button($"Varsayılan ({Shortcut.Default})", () =>
        {
            pending = Shortcut.Default;
            var problem = shell.ApplySentence(settings.SentenceFixEnabled, Shortcut.Default);
            if (problem is null) { settings.SentenceFixShortcut = Shortcut.Default.ToString(); settings.Save(); saved = Shortcut.Default; }
            recorder.Text = saved.ToString();
            ShowStatus(problem);
        }, small: true);
        var enabled = Ui.Check("Noktalama düzeltici açık", settings.SentenceFixEnabled, v =>
        {
            settings.SentenceFixEnabled = v;
            settings.Save();
            ShowStatus(shell.ApplySentence(v, Shortcut.Parse(settings.SentenceFixShortcut)));
        });
        ShowStatus(null);
        page.Children.Add(Section("Noktalama düzeltici", "Bir sohbette (WhatsApp, Ferdium, tarayıcı…) metni seç ve kısayola bas: seçili metin yerinde düzeltilir.",
            enabled,
            Ui.Row(8, Ui.Caption("Kısayol"), recorder, save, reset),
            status,
            Ui.Caption("Kurallar (Almanca): her cümlenin ilk kelimesi büyük harf · cümle içindeki kelimeler küçük harf · " +
                       "Sie / Ihnen / Ihr… olduğu gibi kalır · noktalama işaretleri silinir · boşluk ve satır sonları korunur. " +
                       "Panonun eski içeriği işlemden sonra geri konur.", wrap: true)));
        var input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 80, Text = "ich glaube, dass Ich recht habe. kommst du auch?" };
        var output = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 80, Background = Ui.Layer };
        void Preview() => output.Text = GermanSentenceFormatter.Format(input.Text);
        input.TextChanged += (_, _) => Preview();
        Preview();
        page.Children.Add(Section("Dene", "Yazdıkça düzeltilmiş hâli altta görünür.", input, output));
        sentenceHost.Content = page;
    }

    // ---------- Genel ----------

    public void RenderGeneral()
    {
        var page = new StackPanel();
        page.Children.Add(Section("Başlangıç", "Gözcü bildirim alanında (saatin yanında) küçük bir simge olarak çalışır.",
            Ui.Check("Windows oturumu açılınca Gözcü’yü başlat", Autostart.IsEnabled, v => { try { Autostart.Set(v); } catch (Exception e) { Log.Write("başlangıç: " + e.Message); } })));
        page.Children.Add(Section("Gizlilik", null,
            Ui.Caption("Gözcü sohbet içeriğini okumaz: yalnız açık sohbetin başlığındaki numarayı ve senin kendi yazdıklarını (bellekte, ipucu için) kullanır. " +
                       "Payda’ya yalnız sen Kaydet / Hatırlat / Ses üret / İşaretle düğmesine basınca yazar.", wrap: true)));
        var updater = shell.Updater;
        var status = Ui.Caption(updater.Available is { } u ? $"Yeni sürüm hazır: {u.Version}" : "Yeni sürüm çıkınca burada ve saatin yanında uyarı görünür.", wrap: true);
        if (updater.Available is not null) status.Foreground = Ui.Green;
        var updateRow = Ui.Row(8);
        if (updater.Available is { } available)
            Ui.Add(updateRow, Ui.Button(updater.Busy ? "Güncelleniyor…" : $"Şimdi güncelle ({available.Version})", () => shell.InstallUpdate(), primary: true, small: true), 0);
        Ui.Add(updateRow, Ui.Button("Güncellemeleri denetle", async () =>
        {
            status.Text = "Denetleniyor…";
            status.Text = await updater.CheckAsync();
            RenderGeneral();
        }, small: true), updateRow.Children.Count > 0 ? 8 : 0);
        page.Children.Add(Section("Güncelleme", $"Kurulu sürüm: {Updater.CurrentVersion}", Ui.Column(8, status, updateRow)));
        page.Children.Add(Section("Hakkında", $"Gözcü for Windows {Updater.CurrentVersion}",
            Ui.Row(8,
                Ui.Button("Günlük klasörünü aç", () => Process.Start("explorer.exe", AppPaths.Root), small: true),
                Ui.Button("Ses klasörünü aç", () => { Directory.CreateDirectory(AppPaths.VoiceFolder); Process.Start("explorer.exe", AppPaths.VoiceFolder); }, small: true))));
        generalHost.Content = page;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Kapat = gizle; Gözcü bildirim alanında çalışmaya devam eder (Çıkış tepsi menüsünde).
        if (!shell.Exiting) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
