using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

public sealed partial class MainWindow
{
    public void RenderGeneral()
    {
        if (ActiveTool != "general") return;
        var page = new StackPanel();
        page.Children.Add(Section("Başlangıç", "Gözcü bildirim alanında (saatin yanında) küçük bir simge olarak çalışır.",
            Ui.Check("Windows oturumu açılınca Gözcü’yü başlat", Autostart.IsEnabled, v => { try { Autostart.Set(v); } catch (Exception e) { Log.Write("başlangıç: " + e.Message); } })));
        page.Children.Add(Section("Gizlilik", null,
            Ui.Caption("Gözcü sohbet içeriğini okumaz: yalnız açık sohbetin başlığındaki numarayı ve senin kendi yazdıklarını (bellekte, ipucu için) kullanır. " +
                       "Payda’ya yalnız sen Kaydet / Hatırlat / Ses üret / İşaretle düğmesine basınca yazar.", wrap: true),
            Ui.Check("Hata raporlarını otomatik gönder (numara ve mesaj gönderilmez)", service.Settings.SendReports,
                v => { service.Settings.SendReports = v; service.Settings.Save(); })));
        var ferdium = Ui.Caption(FerdiumFixer.StatusText, wrap: true);
        page.Children.Add(Section("Ferdium", null,
            Ui.Check("Telegram bildirimleri ve liste etiketleri", service.Settings.FerdiumTelegram, async v =>
            {
                service.Settings.FerdiumTelegram = v;
                service.Settings.Save();
                await shell.FixFerdiumAsync();
                ferdium.Text = FerdiumFixer.StatusText;
            }),
            ferdium));
        var updater = shell.Updater;
        var status = Ui.Caption(updater.Available is { } u ? $"Yeni sürüm hazır: {u.Version}" : "Yeni sürüm çıkınca kendiliğinden iner ve bilgisayarı kullanmadığın bir anda kurulur. Burada ve saatin yanında uyarı görünür.", wrap: true);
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
}
