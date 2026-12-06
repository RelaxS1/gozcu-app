using System.Windows;
using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    static async Task DesktopToolsTest(Report r, string dir)
    {
        var main = new MainWindow(PreviewService(false),
            new RepliesStore(Path.Combine(dir, "veri", "yanitlar-araclar.json"), persists: false), new PreviewHost());
        main.Show();
        try
        {
            // Sahip: Windows'ta Görev Yöneticisi YOK (Mac'te var).
            r.Check(ToolIndex(main, "Görev Yöneticisi") < 0 && !ToolboxCatalog.Shared.Tools.Any(t => t.Id == "tasks"), "Görev Yöneticisi Windows'ta yok");
            foreach (var (name, file) in new[] { ("OtoTıklayıcı", "ototiklayici.png"), ("İzinler", "izinler.png") })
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
