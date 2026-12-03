using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Gozcu.App;

sealed class TasksPage : StackPanel
{
    readonly TasksSettings settings = TasksSettings.Load();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly TextBlock usage = Ui.Caption("");
    readonly TextBlock feedback = Ui.Caption("", wrap: true);
    readonly StackPanel rows = Ui.Column(6);
    readonly TextBox search = new();
    TaskSnapshot snapshot = TaskSnapshot.Empty;
    IReadOnlyList<StartupItem> startup = [];
    bool refreshing;
    bool changing;

    public TasksPage()
    {
        string[] tabs = ["Uygulamalar", "Arka plan", "Başlangıç"];
        string[] sorts = ["Bellek", "CPU", "Ad"];
        settings.Tab = Math.Clamp(settings.Tab, 0, tabs.Length - 1);
        settings.Sort = Math.Clamp(settings.Sort, 0, sorts.Length - 1);
        search.ToolTip = "İşlem veya başlangıç öğesi ara";
        search.TextChanged += (_, _) => Render();
        Children.Add(Ui.Column(10, Ui.Title("Görev Yöneticisi"), usage,
            Ui.Row(8, Ui.Combo(tabs, tabs[settings.Tab], tab => { settings.Tab = Array.IndexOf(tabs, tab); settings.Save(); Render(); _ = Refresh(); }, 155),
                Ui.Combo(sorts, sorts[settings.Sort], sort => { settings.Sort = Array.IndexOf(sorts, sort); settings.Save(); Render(); }, 100)),
            Ui.Caption("Ara"), search, feedback, rows));
        timer.Tick += async (_, _) => { if (!IsKeyboardFocusWithin || search.IsKeyboardFocused) await Refresh(); };
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) { timer.Start(); await Refresh(); }
            else timer.Stop();
        };
        Unloaded += (_, _) => timer.Stop();
    }

    async Task Refresh()
    {
        if (!IsVisible || refreshing || changing) return;
        refreshing = true;
        var showStartup = settings.Tab == 2;
        try
        {
            if (showStartup) startup = await Task.Run(StartupItems.Scan);
            else snapshot = await Task.Run(() => TaskMonitor.Shared.Sample());
            if (IsVisible && showStartup == (settings.Tab == 2)) Render();
        }
        catch (Exception error) { feedback.Text = error.Message; }
        finally { refreshing = false; }
    }

    void Render()
    {
        if (changing) return;
        var stats = snapshot.Stats;
        usage.Text = stats.MemTotal == 0 ? "" :
            $"CPU {TaskFormat.Percent(stats.Cpu)} · Bellek {TaskFormat.Bytes(stats.MemUsed)} / {TaskFormat.Bytes(stats.MemTotal)} · {snapshot.Total} süreç";
        var query = search.Text.Trim();
        rows.Children.Clear();
        if (settings.Tab == 2)
        {
            foreach (var item in startup.Where(item => Matches(item.Title + " " + item.Command, query)))
                rows.Children.Add(Ui.Column(3, Ui.Check(item.Title, item.Enabled, enabled => _ = SetStartup(item, enabled)),
                    Ui.Caption(item.Section)));
            return;
        }
        IEnumerable<TaskGroup> groups = settings.Tab == 0 ? snapshot.Apps : snapshot.Installed.Concat(snapshot.System);
        groups = groups.Where(group => Matches(group.Name + " " + group.SearchText, query));
        groups = settings.Sort switch
        {
            1 => groups.OrderByDescending(group => group.Cpu),
            2 => groups.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => groups.OrderByDescending(group => group.MemBytes),
        };
        foreach (var group in groups)
        {
            var close = Ui.Button("Kapat", () => CloseGroup(group), small: true);
            close.IsEnabled = !group.Protected;
            var title = Ui.Text(group.Name, weight: FontWeights.SemiBold, wrap: true);
            var row = Ui.Column(3, title, Ui.Caption($"{TaskFormat.Percent(group.Cpu)} CPU · {TaskFormat.Bytes(group.MemBytes)} · {group.Pids.Count} süreç"),
                close);
            if (group.Icon is { } icon)
                rows.Children.Add(Ui.Row(8, new Image { Source = icon, Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Top }, row));
            else rows.Children.Add(row);
        }
    }

    static bool Matches(string value, string query) => value.Contains(query, StringComparison.CurrentCultureIgnoreCase);

    void CloseGroup(TaskGroup group)
    {
        if (MessageBox.Show(Window.GetWindow(this), $"{group.Name} kapatılsın mı?", "Görev Yöneticisi",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var count = TaskActions.PostClose(group, appWindowsOnly: false);
        feedback.Text = count > 0 ? "Kapatma isteği gönderildi." : "Kapatılabilecek pencere bulunamadı.";
    }

    async Task SetStartup(StartupItem item, bool enabled)
    {
        if (changing) return;
        changing = true;
        IsEnabled = false;
        try
        {
            var outcome = await StartupItems.SetEnabled(item, enabled, allowElevation: true);
            feedback.Text = outcome.IsOk ? "Başlangıç ayarı kaydedildi." : outcome.Message;
            startup = await Task.Run(StartupItems.Scan);
        }
        catch (Exception error) { feedback.Text = error.Message; }
        finally { changing = false; IsEnabled = true; Render(); }
    }
}
