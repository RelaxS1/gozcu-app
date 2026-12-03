using System.Windows;

namespace Gozcu.App;

public static partial class SelfTest
{
    static async Task DesktopToolsTest(Report r, string dir)
    {
        using var monitor = new TaskMonitor();
        var snapshot = await Task.Run(() => monitor.Sample(withGpu: false));
        r.Check(snapshot.Total > 0 && snapshot.Stats.MemTotal > 0, "Görev Yöneticisi: canlı süreçler ve bellek okundu");

        var main = new MainWindow(PreviewService(false),
            new RepliesStore(Path.Combine(dir, "veri", "yanitlar-araclar.json"), persists: false), new PreviewHost());
        main.Show();
        try
        {
            foreach (var (name, file) in new[] { ("Görev Yöneticisi", "gorev-yoneticisi.png"), ("OtoTıklayıcı", "ototiklayici.png"), ("İzinler", "izinler.png") })
            {
                var index = ToolIndex(main, name);
                r.Check(index >= 0, $"{name}: sol araç listesinde");
                if (index < 0) continue;
                main.ShowTab(index);
                await Task.Delay(500);
                main.UpdateLayout();
                SavePng((FrameworkElement)main.Content, Path.Combine(dir, file));
            }
            r.Check(!Repeater.Shared.Enabled, "OtoTıklayıcı: ilk kullanımda kapalı");
        }
        finally { main.Close(); }
    }
}
