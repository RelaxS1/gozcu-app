using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>
    /// Engelsiz Erişim, sayfanın düğmelerinin kullandığı yolla uçtan uca: motoru resmî GitHub sürümünden gerçekten indirir ve
    /// SHA-256 ile doğrular; Aç (ayrı yönetici süreci) → hizmet + WinDivert sürücüsü çalışıyor, şifreli DNS uygulandı; Windows açılınca
    /// başlat; Kapat → DNS eski hâline döndü; Kaldır → hizmet, sürücü, dosyalar, ayar ve DNS/DoH kayıtlarında iz kalmadı.
    /// Hizmet ve DNS değiştirdiği için bu adımlar yalnız GitHub'ın (yönetici yetkili, tek kullanımlık) Windows makinesinde çalışır.
    /// GitHub makinesi Türkiye'de değildir: Discord/Roblox'a ulaşılması engelin AŞILDIĞINI değil, motorun ağı bozmadığını gösterir.
    /// </summary>
    static async Task AccessTest(Report r, string dir)
    {
        r.Check(AccessCatalog.NormalizeDomain("https://www.Ornek.com/yol?x=1") == "www.ornek.com"
                && AccessCatalog.NormalizeDomain("--wf-raw=@x") is null
                && AccessCatalog.NormalizeDomain("a b.com") is null
                && AccessCatalog.NormalizeDomain("ornek.com\" --wf-raw=x") is null
                && AccessCatalog.NormalizeDomain("çiçek.com.tr") == "xn--iek-1lab.com.tr",
            "erişim: alan adı doğrulama (komut satırına yalnız geçerli alan adı gider)",
            AccessCatalog.NormalizeDomain("çiçek.com.tr") ?? "-");
        var sample = new AccessSettings { ExtraDomains = ["ornek.com", "kötü alan"] };
        var sampleArgs = AccessCatalog.Arguments(@"C:\Program Files\Gozcu\Erisim", sample, AccessCatalog.Strategies[0]);
        r.Check(sampleArgs.Contains("discord.com") && sampleArgs.Contains("roblox.com") && sampleArgs.Contains("ornek.com") && !sampleArgs.Contains("kötü")
                && sampleArgs.Contains("--filter-l7=discord,stun") && sampleArgs.Contains("windivert_part.discord_media.txt"),
            "erişim: winws ayarı (Discord + Roblox + ek site, Discord ses profili)");
        var noDiscord = AccessCatalog.Arguments(@"C:\x", new AccessSettings { Discord = false }, AccessCatalog.Strategies[1]);
        r.Check(!noDiscord.Contains("discord") && noDiscord.Contains("roblox.com"), "erişim: Discord kapalıyken Discord ses profili ve alan adları yok");

        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
        {
            r.Note("erişim: hizmet/DNS adımları yalnız GitHub’ın Windows makinesinde sınanır (bu makinede atlandı)");
            return;
        }
        if (!AccessAdmin.IsAdministrator()) { r.Check(false, "erişim: CI makinesi yönetici değil; hizmet adımları sınanamadı"); return; }

        var adapters = DnsSwitch.Adapters().Select(a => a.Id).ToList();
        r.Note($"erişim: wlanapi.dll {(File.Exists(Path.Combine(Environment.SystemDirectory, "wlanapi.dll")) ? "var" : "YOK")} · " +
               $"bağdaştırıcılar: {string.Join(", ", DnsSwitch.Adapters().Select(a => $"{a.Name} ({a.NetworkInterfaceType})"))}");
        AccessEngine.ToolsRootOverride = Path.Combine(dir, "araclar");
        var before = DnsState(adapters);
        r.Note("erişim: DNS önce — " + before);
        var page = new AccessPage();
        try
        {
            var clock = Stopwatch.StartNew();
            // Saf indirme/doğrulama sınaması geçici klasöre: gerçek Aç ayrıca motoru doğrudan Program Files'a indirir.
            var dlDir = Path.Combine(dir, "indir");
            var error = await AccessEngine.DownloadAsync(dlDir);
            r.Check(error is null && AccessEngine.VerifyDir(dlDir),
                "erişim: zapret resmî GitHub sürümünden indirildi; paketin ve 8 dosyanın SHA-256’sı doğrulandı", error ?? $"{clock.ElapsedMilliseconds} ms");
            if (error is not null) return;
            // Kaldırıcı sınaması (windows.yml) Aç'ı kurulu Gözcü ile çalıştırır: doğrulanmış motorun bir kopyası ona bırakılır.
            if (Environment.GetEnvironmentVariable("GOZCU_SINAMA_MOTOR") is { Length: > 0 } keep)
            {
                var copy = Path.Combine(keep, "zapret-" + AccessCatalog.Version);
                Directory.CreateDirectory(copy);
                foreach (var f in AccessCatalog.Files) File.Copy(Path.Combine(dlDir, f.Name), Path.Combine(copy, f.Name), true);
                r.Note("erişim: doğrulanmış motor kaldırıcı sınaması için bırakıldı → " + copy);
            }

            // Defender istisna komutları (yanlış alarm için): doğru klasörle eklenip sonra tamamen siliniyor mu? Defender yoksa/pasifse sınanamaz.
            var (dstate, ddetail) = Defender.Status();
            r.Note($"erişim: Defender durumu — {dstate} ({ddetail})");
            var probe = Path.Combine(dir, "defender-sinama");
            Directory.CreateDirectory(probe);
            var added = Defender.AddExclusion(probe);
            var listed = Defender.HasExclusion(probe);
            var cleared = Defender.RemoveExclusion(probe);
            if (added && listed)
                r.Check(cleared && !Defender.HasExclusion(probe), "erişim: Defender istisnası doğru klasörle eklendi ve sonra tamamen silindi", probe);
            else
                r.Note("erişim: Defender istisna komutları bu makinede sınanamadı (Defender/MpPreference yok ya da pasif); gerçek kullanımda yalnız motor klasörü hariç tutulur, Kaldır'da silinir");

            var tampered = Path.Combine(dir, "erisim-bozuk");
            Directory.CreateDirectory(tampered);
            foreach (var f in AccessCatalog.Files) File.Copy(Path.Combine(dlDir, f.Name), Path.Combine(tampered, f.Name), true);
            var intact = AccessEngine.VerifyDir(tampered);
            await File.AppendAllTextAsync(Path.Combine(tampered, "winws.exe"), "x");
            r.Check(intact && !AccessEngine.VerifyDir(tampered), "erişim: tek baytı değişmiş motor dosyası reddedilir");
            Directory.Delete(tampered, true);

            clock.Restart();
            var on = await page.TurnOnAsync();
            var status = page.Engine.Status();
            r.Check(on.Ok && status.Running, "erişim: Aç → yönetici adımı (ayrı süreç) hizmeti kurdu ve başlattı", $"{on.Message} · {clock.ElapsedMilliseconds} ms");
            var driver = WinService.Query(AccessCatalog.DriverService);
            r.Check(driver.State == WinService.Running, "erişim: WinDivert sürücüsü yüklü (paketler gerçekten işleniyor)", $"durum {driver.State}");
            var processes = WinwsPaths();
            r.Check(processes.Count > 0 && processes.All(p => p.StartsWith(AccessEngine.InstallDir, StringComparison.OrdinalIgnoreCase)),
                "erişim: winws Program Files’tan çalışıyor (kullanıcı klasöründen değil)", string.Join(", ", processes));
            if (dstate == Defender.State.Active)
                r.Check(Defender.HasExclusion(AccessEngine.InstallDir), "erişim: Aç → yalnız motor klasörü Defender istisnasına eklendi (yanlış alarm önlendi)", AccessEngine.InstallDir);
            else
                r.Note("erişim: Defender etkin değil; Aç istisna eklemedi (CI'da Defender çoğunlukla pasif, motor kullanıcı alanı olmadan da indi)");
            var applied = adapters.All(id => DnsSwitch.ReadNameServer("Tcpip", id).Contains("1.1.1.1"));
            r.Check(status.DnsApplied && applied, "erişim: şifreli DNS uygulandı (Cloudflare + DoH), eski ayar yedeklendi", DnsState(adapters));
            bool resolves;
            try { resolves = (await Dns.GetHostAddressesAsync("discord.com")).Length > 0; }
            catch { resolves = false; }
            r.Check(resolves && on.Probes.GetValueOrDefault("internet") && on.Probes.GetValueOrDefault("discord.com") && on.Probes.GetValueOrDefault("roblox.com"),
                "erişim: motor + şifreli DNS açıkken internet, discord.com ve roblox.com’a ulaşılıyor (CI Türkiye’de değil: engelin aşıldığı burada sınanamaz)",
                AccessEngine.Describe(on.Probes));

            await AccessScreenshot(r, dir);

            var autoOn = await page.SetStartWithWindowsAsync(true);
            var isAuto = WinService.Query(AccessCatalog.ServiceName).AutoStart;
            var autoOff = await page.SetStartWithWindowsAsync(false);
            var isManual = !WinService.Query(AccessCatalog.ServiceName).AutoStart;
            r.Check(autoOn.Ok && isAuto && autoOff.Ok && isManual, "erişim: Windows açılınca başlat aç/kapat (hizmet başlangıç türü)", $"{autoOn.Message} / {autoOff.Message}");

            var off = await page.TurnOffAsync();
            var afterOff = DnsState(adapters);
            r.Check(off.Ok && WinService.Query(AccessCatalog.ServiceName).State == WinService.Stopped && afterOff == before && !page.Engine.Status().DnsApplied,
                "erişim: Kapat → motor durdu, DNS ve DoH kayıtları eski hâline döndü", off.Message + (afterOff == before ? "" : " · sonra: " + afterOff));
        }
        finally
        {
            var removed = await page.UninstallAsync();
            await Task.Delay(500);
            var after = DnsState(adapters);
            var leftovers = new List<string>();
            if (WinService.Query(AccessCatalog.ServiceName).Exists) leftovers.Add("hizmet");
            if (WinService.Query(AccessCatalog.DriverService).Exists) leftovers.Add("WinDivert sürücüsü");
            if (WinwsPaths().Count > 0) leftovers.Add("winws süreci");
            if (Directory.Exists(AccessEngine.InstallDir)) leftovers.Add(AccessEngine.InstallDir);
            if (Directory.Exists(AccessEngine.EngineDir)) leftovers.Add(AccessEngine.EngineDir);
            if (File.Exists(AccessEngine.SettingsPath)) leftovers.Add("erisim.json");
            if (after != before) leftovers.Add("DNS: " + after);
            if (Defender.HasExclusion(AccessEngine.InstallDir)) leftovers.Add("Defender istisnası");
            r.Check(removed.Ok && leftovers.Count == 0,
                "erişim: Kaldır → iz kalmadı (hizmet, WinDivert sürücüsü, Program Files, indirilen motor, ayar, DNS + DoH kayıtları, Defender istisnası)",
                removed.Message + (leftovers.Count > 0 ? " · kalan: " + string.Join(", ", leftovers) : ""));
            AccessEngine.ToolsRootOverride = null;
        }
    }

    /// <summary>Ana pencerede soldaki listeden "Engelsiz Erişim"e tıklanmış hâli (motor açıkken).</summary>
    static async Task AccessScreenshot(Report r, string dir)
    {
        var main = new MainWindow(PreviewService(false), new RepliesStore(Path.Combine(dir, "veri", "yanitlar-erisim.json"), persists: false), new PreviewHost());
        var nav = FindNav(main, "Engelsiz Erişim");
        nav?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        main.Show();
        await Task.Delay(800);
        main.UpdateLayout();
        var path = Path.Combine(dir, "ana-erisim.png");
        if (main.Content is FrameworkElement content) SavePng(content, path);
        r.Check(nav is not null && File.Exists(path), "erişim: ana pencerede Engelsiz Erişim sayfası çizildi (ana-erisim.png)");
        main.Hide();
    }

    static Button? FindNav(DependencyObject root, string title)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button && button.Content is DependencyObject content && HasText(content, title)) return button;
            if (FindNav(child, title) is { } found) return found;
        }
        return null;
    }

    static bool HasText(DependencyObject node, string text) =>
        node is TextBlock block && block.Text == text || LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().Any(c => HasText(c, text));

    static List<string> WinwsPaths()
    {
        var list = new List<string>();
        foreach (var process in Process.GetProcessesByName("winws"))
        {
            try { list.Add(process.MainModule?.FileName ?? "?"); }
            catch { list.Add("?"); }
            finally { process.Dispose(); }
        }
        return list;
    }

    /// <summary>Bağdaştırıcıların DNS ayarı (statik liste; boş = DHCP) ve DoH kayıt anahtarları: önce/sonra karşılaştırması için.</summary>
    static string DnsState(IEnumerable<string> ids) => string.Join(" | ", ids.Select(id =>
        $"v4[{DnsSwitch.ReadNameServer("Tcpip", id)}] v6[{DnsSwitch.ReadNameServer("Tcpip6", id)}] doh[{DohKeys(id)}]"));

    static string DohKeys(string id)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters\{id}");
        if (key is null) return "-";
        var names = new List<string>();
        void Walk(RegistryKey node, string prefix)
        {
            foreach (var name in node.GetSubKeyNames())
            {
                names.Add(prefix + name);
                using var child = node.OpenSubKey(name);
                if (child is not null) Walk(child, prefix + name + "\\");
            }
        }
        Walk(key, "");
        return string.Join(",", names);
    }
}
