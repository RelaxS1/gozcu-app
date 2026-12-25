using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>Ana pencere: Payda (giriş, proje, hesap eşleme, kart ayarları, metinler, hatırlatma, ses), Hazır Yanıtlar, Genel.</summary>
public sealed partial class MainWindow : Window
{
    readonly PaydaService service;
    readonly RepliesStore replies;
    readonly IShellHost shell;
    readonly ContentControl paydaHost = new(), repliesHost = new(), sentenceHost = new(), generalHost = new();
    /// <summary>Mac'teki gibi solda araç listesi; sağda seçili sayfa.</summary>
    readonly List<(ToolboxTool Tool, Lazy<UIElement> Page, Button Row)> pages = new();
    int selected = -1;
    readonly ContentControl pageHost = new();
    readonly StackPanel nav = new();
    /// <summary>Sekmelerin üstünde: yeni sürüm varken turuncu "Güncelle" şeridi.</summary>
    readonly ContentControl updateHost = new();
    readonly ContentControl permissionsHost = new();

    public MainWindow(PaydaService service, RepliesStore replies, IShellHost shell)
    {
        this.service = service;
        this.replies = replies;
        this.shell = shell;
        Title = "Gözcü";
        // NETLİK: küçük yazılar piksel ızgarasına oturur (ClearType, Display), yerleşim tam piksele yuvarlanır.
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        var layout = ToolboxPresentation.Layout;
        Width = layout.WindowWidth;
        Height = layout.WindowHeight;
        MinWidth = layout.MinimumWidth;
        MinHeight = layout.MinimumHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Application.Current?.Resources["GozcuIcon"] is ImageSource icon) Icon = icon;

        foreach (var tool in ToolboxCatalog.Shared.Tools)
        {
            var index = pages.Count;
            var row = ToolboxPresentation.Row(tool, () => ShowTab(index));
            pages.Add((tool, new Lazy<UIElement>(() => CreatePage(tool.Id)), row));
            nav.Children.Add(row);
        }

        var brand = Ui.Row(10, ToolboxPresentation.Icon(ToolboxCatalog.Shared.Tools[0], 34),
            Ui.Column(0, Ui.Text("Gözcü", 17, FontWeights.Bold, ToolboxPresentation.Text),
                Ui.Text(layout.Subheading, 11, color: ToolboxPresentation.Secondary)));
        brand.Margin = new Thickness(6, 36, 6, 18);
        var toolsHeader = Ui.Text("ARAÇLAR", 10.5, FontWeights.SemiBold, ToolboxPresentation.Secondary);
        toolsHeader.Margin = new Thickness(10, 0, 0, 6);
        var sidebarContent = new DockPanel();
        DockPanel.SetDock(brand, Dock.Top);
        DockPanel.SetDock(toolsHeader, Dock.Top);
        sidebarContent.Children.Add(brand);
        sidebarContent.Children.Add(toolsHeader);
        var version = Ui.Text($"Sürüm {Updater.CurrentVersion}", 11, color: ToolboxPresentation.Secondary);
        version.Margin = new Thickness(10, 8, 0, 0);
        DockPanel.SetDock(version, Dock.Bottom);
        sidebarContent.Children.Add(version);
        sidebarContent.Children.Add(new ScrollViewer
        {
            Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        var sidebar = new Border
        {
            Width = layout.SidebarWidth, Padding = new Thickness(12, 0, 12, 14), Child = sidebarContent,
            Background = ToolboxPresentation.Sidebar, BorderBrush = ToolboxPresentation.Stroke, BorderThickness = new Thickness(0, 0, 1, 0),
        };
        var right = new DockPanel { Background = ToolboxPresentation.Canvas };
        DockPanel.SetDock(updateHost, Dock.Top);
        right.Children.Add(updateHost);
        right.Children.Add(pageHost);
        var root = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        root.Children.Add(right);
        Content = root;
        ShowTab(0);
        service.Changed += () =>
        {
            if (Dispatcher.CheckAccess()) RefreshPaydaIfVisible();
            else Dispatcher.BeginInvoke(RefreshPaydaIfVisible);
        };
        replies.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && ActiveTool == "replies") RenderReplies();
        });
        Activated += (_, _) =>
        {
            RefreshPaydaIfVisible();
            Requirements.Invalidate();
            RenderUpdate();
            if (ActiveTool == "general") RenderGeneral();
            if (ActiveTool == "permissions") RenderPermissions();
        };
    }

    string? ActiveTool => selected >= 0 ? pages[selected].Tool.Id : null;

    void RefreshPaydaIfVisible()
    {
        if (IsVisible && ActiveTool == "payda" && !paydaHost.IsKeyboardFocusWithin) RenderPayda();
    }

    UIElement CreatePage(string id) => Scroll(id switch
    {
        "home" => BuildHome(),
        "translation" => new EkranCeviriPage(),
        "video" => new VideoPage(),
        "replies" => repliesHost,
        "repeater" => new RepeaterPage(Repeater.Shared),
        "access" => new AccessPage(),
        "payda" => paydaHost,
        "sentence" => sentenceHost,
        "general" => generalHost,
        "permissions" => permissionsHost,
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Bilinmeyen Gözcü aracı."),
    });

    UIElement BuildHome()
    {
        var layout = ToolboxPresentation.Layout;
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1, Margin = new Thickness(0, 0, -layout.Gap, 0) };
        foreach (var tool in ToolboxCatalog.Shared.Tools)
        {
            if (tool.Id is "home" or "general" or "permissions") continue;
            cards.Children.Add(ToolboxPresentation.HomeCard(tool, () => ShowTool(tool.Id)));
        }
        cards.SizeChanged += (_, _) =>
        {
            var columns = Math.Max(1, (int)(cards.ActualWidth / (layout.CardWidth + layout.Gap)));
            if (cards.Columns != columns) cards.Columns = columns;
        };
        return Ui.Column(16, Ui.Column(4, Ui.Text("Gözcü", 30, FontWeights.Bold, ToolboxPresentation.Text),
            Ui.Text(layout.Subtitle, 13, color: ToolboxPresentation.Secondary)), cards);
    }

    void ShowTool(string id) => ShowTab(pages.FindIndex(p => p.Tool.Id == id));

    public void ShowPage(string title) => ShowTab(pages.FindIndex(p => p.Tool.Title == title));

    public void ShowTab(int index)
    {
        if (index < 0 || index >= pages.Count || index == selected) return;
        if (selected >= 0) pages[selected].Row.Background = Brushes.Transparent;
        selected = index;
        var page = pages[index];
        page.Row.Background = ToolboxPresentation.Selection;
        pageHost.Content = page.Page.Value;
        switch (page.Tool.Id)
        {
            case "payda": RenderPayda(); break;
            case "replies": RenderReplies(); break;
            case "sentence": RenderSentence(); break;
            case "general": RenderGeneral(); break;
            case "permissions": RenderPermissions(); break;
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
            var mark = Ui.Text(need.Ok ? "✓" : need.RequiredAtLaunch ? "!" : "•", 15, FontWeights.Bold, need.Ok ? Ui.Green : need.RequiredAtLaunch ? Ui.Red : Ui.Secondary);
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
        if (updater.Available is not { } update || !(shell.UpdateNeedsClick || updater.Busy)) return null;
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
        Content = new Border { Padding = new Thickness(ToolboxPresentation.Layout.PagePadding), Child = content },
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

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Kapat = gizle; Gözcü bildirim alanında çalışmaya devam eder (Çıkış tepsi menüsünde).
        if (!shell.Exiting) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
