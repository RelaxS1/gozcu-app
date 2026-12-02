using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Gozcu.App;

/// <summary>
/// Ekran Çeviri aracı: önce ağsız (sahte GitHub) bozuk/özetsiz paketin kurulmadığı sınanır; sonra GERÇEK GitHub'dan
/// (RelaxS1/EkranCeviri son sürüm) EkranCeviri.exe indirilir, SHA-256 GitHub özetiyle doğrulanır, "Gözcü açılınca başlat"
/// yoluyla başlatılır, sürecin açıldığı görülür, sayfanın ekran görüntüsü alınır ve kapatılır. Bu adım ağa çıkar
/// (yalnız api.github.com + github.com indirmesi); indirilen dosya sonunda silinir (kanıt klasörüne 78 MB yüklenmesin).
/// Ekran Çeviri "--sinama" ile açılır: kendi ayarlarını diske yazmaz.
/// </summary>
public static partial class SelfTest
{
    sealed class FakeToolRelease(string json, byte[] package) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri == EkranCeviriTool.LatestUrl)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });
        }
    }

    static string FakeToolJson(string? digest) =>
        "{\"tag_name\":\"v99.0.0\",\"assets\":[{\"name\":\"EkranCeviri.exe\",\"size\":40,"
        + "\"browser_download_url\":\"https://github.com/RelaxS1/EkranCeviri/releases/download/v99.0.0/EkranCeviri.exe\""
        + (digest is null ? "" : ",\"digest\":\"sha256:" + digest + "\"") + "}]}";

    static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in LogicalDescendants(child)) yield return deeper;
        }
    }

    /// <summary>Soldaki araç listesinde başlığı taşıyan satırın sırası (sayfa sırası değişse de doğru sekme seçilir).</summary>
    static int ToolIndex(Window main, string title)
    {
        foreach (var button in LogicalDescendants(main).OfType<Button>())
            if (button.Parent is StackPanel list && LogicalDescendants(button).OfType<TextBlock>().Any(t => t.Text == title))
                return list.Children.IndexOf(button);
        return -1;
    }

    static int EkranCeviriWindows()
    {
        var processes = Process.GetProcessesByName("EkranCeviri");
        try { return processes.Length == 0 ? 0 : EkranCeviriTool.WindowsOf(processes.Select(p => (uint)p.Id).ToHashSet()).Count; }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    static async Task EkranCeviriTest(Report r, string dir)
    {
        var root = Path.Combine(dir, "araclar");
        EkranCeviriTool.DefaultFolder = Path.Combine(root, "EkranCeviri");
        EkranCeviriTool.LaunchArguments = "--sinama";
        static bool HasFiles(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any();
        MainWindow? main = null;
        try
        {
            // a) Ağsız: SHA-256 tutmayan ya da GitHub özeti olmayan paket kurulmaz, dosyası kalmaz.
            var package = Encoding.UTF8.GetBytes("sahte ekran çeviri paketi " + Guid.NewGuid());
            var good = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
            var fakeFolder = Path.Combine(root, "sahte");
            var bad = new EkranCeviriTool(new FakeToolRelease(FakeToolJson(new string('0', 64)), package), fakeFolder);
            await bad.CheckAsync();
            var rejected = "";
            try { if (bad.Latest is { } l) await bad.InstallAsync(l); } catch (InvalidDataException e) { rejected = e.Message; }
            r.Check(bad.Latest is { Version: "99.0.0" } && rejected.Contains("SHA-256") && !bad.IsInstalled && !HasFiles(fakeFolder),
                "Ekran Çeviri: SHA-256 tutmayan paket silindi, kurulmadı", rejected);
            var noDigest = new EkranCeviriTool(new FakeToolRelease(FakeToolJson(null), package), fakeFolder);
            await noDigest.CheckAsync();
            rejected = "";
            try { if (noDigest.Latest is { } l) await noDigest.InstallAsync(l); } catch (InvalidDataException e) { rejected = e.Message; }
            r.Check(noDigest.Latest is { Sha256: null } && rejected.Length > 0 && !noDigest.IsInstalled && !HasFiles(fakeFolder),
                "Ekran Çeviri: GitHub özeti olmayan paket kurulmadı", rejected);

            // b) Gerçek GitHub: son sürüm + özet.
            var tool = new EkranCeviriTool();
            EkranCeviriTool.Shared = tool;
            var answer = await tool.CheckAsync();
            r.Check(tool.Latest is { Sha256.Length: 64 } && tool.Latest.DownloadUrl.Host == "github.com",
                "Ekran Çeviri: GitHub'da son sürüm ve SHA-256 özeti bulundu", $"{answer} · {tool.Latest?.DownloadUrl} · {tool.Latest?.Size} bayt");
            if (tool.Latest is not { } release) return;

            // Sayfa (kurulmamış hâl) — ana pencerede, soldaki listeden seçilerek.
            var replies = new RepliesStore(Path.Combine(dir, "veri", "yanitlar-ekran-ceviri.json"), persists: false);
            main = new MainWindow(PreviewService(false), replies, new PreviewHost());
            var index = ToolIndex(main, "Ekran Çeviri");
            r.Check(index >= 0, "Ekran Çeviri soldaki araç listesinde", $"sıra {index}");
            if (index < 0) return;
            main.ShowTab(index);
            main.Show();
            await Task.Delay(500);
            main.UpdateLayout();
            SavePng((FrameworkElement)main.Content, Path.Combine(dir, "ana-ekran-ceviri-kurulmamis.png"));

            // c) İndir → doğrula → kur.
            var watch = Stopwatch.StartNew();
            var reports = 0;
            await tool.InstallAsync(release, new Progress<(long Done, long Total)>(_ => reports++));
            watch.Stop();
            string onDisk;
            await using (var stream = File.OpenRead(tool.ExePath)) onDisk = Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
            r.Check(onDisk == release.Sha256 && tool.InstalledVersion == release.Version && !File.Exists(tool.ExePath + ".indiriliyor"),
                $"Ekran Çeviri {release.Version}: indirildi, SHA-256 GitHub özetiyle tuttu, kuruldu",
                $"{new FileInfo(tool.ExePath).Length} bayt · {watch.Elapsed.TotalSeconds:0.0} sn · ilerleme {reports} kez · sha256 {onDisk[..12]}…");

            // Güncelleme algısı: kurulu sürüm güncel; GitHub 99.0.0 derse "Güncelle" çıkar (sahte yanıt, aynı klasör, kurmadan).
            var newer = new EkranCeviriTool(new FakeToolRelease(FakeToolJson(good), package), tool.Folder);
            await newer.CheckAsync();
            r.Check(!tool.UpdateAvailable && newer.UpdateAvailable, "Ekran Çeviri: güncel sürümde güncelleme yok, yenisi çıkınca var",
                $"kurulu {tool.InstalledVersion} · sahte son sürüm {newer.Latest?.Version}");

            // d) "Gözcü açılınca başlat": kapalıyken başlatmaz, açıkken başlatır (Shell'in açılışta çağırdığı yol).
            EkranCeviriTool.StartWithGozcu = false;
            var offResult = EkranCeviriTool.StartIfWanted();
            await Task.Delay(1500);
            r.Check(offResult is null && !EkranCeviriTool.IsRunning, "Ekran Çeviri: ayar kapalıyken Gözcü onu başlatmadı");
            EkranCeviriTool.StartWithGozcu = true;
            var saved = File.Exists(EkranCeviriTool.SettingsPath) ? File.ReadAllText(EkranCeviriTool.SettingsPath) : "";
            r.Check(EkranCeviriTool.StartWithGozcu, "Ekran Çeviri: “Gözcü açılınca başlat” ayarı kendi dosyasına yazıldı", saved);
            var startResult = EkranCeviriTool.StartIfWanted();
            var windows = 0;
            watch.Restart();
            for (var i = 0; i < 100 && !(EkranCeviriTool.IsRunning && (windows = EkranCeviriWindows()) > 0); i++) await Task.Delay(250);
            await Task.Delay(3000);   // açılışta çökmediğini görmek için bekle
            windows = EkranCeviriWindows();
            var running = Process.GetProcessesByName("EkranCeviri");
            var path = "";
            try { path = running.FirstOrDefault()?.MainModule?.FileName ?? ""; } catch { }
            foreach (var p in running) p.Dispose();
            r.Check(startResult is null && running.Length == 1 && windows > 0 && string.Equals(path, tool.ExePath, StringComparison.OrdinalIgnoreCase),
                "Ekran Çeviri: Gözcü başlattı, süreç açık ve penceresi var",
                $"{running.Length} süreç · {windows} pencere · {watch.Elapsed.TotalSeconds:0.0} sn · {startResult ?? path}");

            // Sayfa (çalışıyor hâli)
            if (LogicalDescendants(main).OfType<EkranCeviriPage>().FirstOrDefault() is { } page) page.Render();
            await Task.Delay(400);
            main.UpdateLayout();
            SavePng((FrameworkElement)main.Content, Path.Combine(dir, "ana-ekran-ceviri.png"));
            r.Note("ekran görüntüleri: ana-ekran-ceviri-kurulmamis, ana-ekran-ceviri");

            // e) Kapat
            var closed = await EkranCeviriTool.CloseAsync();
            await Task.Delay(500);
            r.Check(closed is not null && !EkranCeviriTool.IsRunning && Process.GetProcessesByName("EkranCeviri").Length == 0,
                "Ekran Çeviri: Kapat süreci sonlandırdı", closed switch { true => "nazikçe (oturum kapanışı iletisiyle)", false => "zorla (nazik kapatma 6 sn'de sonuç vermedi)", _ => "açık süreç yoktu" });
        }
        catch (Exception e) { r.Check(false, "Ekran Çeviri sınaması beklenmedik biçimde durdu", e.ToString()); }
        finally
        {
            main?.Hide();
            EkranCeviriTool.StartWithGozcu = false;
            EkranCeviriTool.LaunchArguments = "";
            if (EkranCeviriTool.IsRunning) await EkranCeviriTool.CloseAsync();
            try { Directory.Delete(root, true); } catch (Exception e) { r.Note("araç klasörü silinemedi: " + e.Message); }
        }
    }
}
