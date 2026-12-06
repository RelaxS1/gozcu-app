using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace Gozcu.App;

/// <summary>
/// Engelsiz Erişim'in yönetici olarak çalışan adımı: `Gozcu.exe --erisim-yonetici &lt;komut&gt; &lt;ayar klasörü&gt; &lt;indirme klasörü&gt;`.
/// Yalnız kullanıcı sayfada Aç / Kapat / Kaldır / Windows açılınca başlat'a basınca (UAC onayıyla) çalışır.
/// Komutlar: ac, kapat, kaldir, baslangic. Sonuç AppPaths.Root\erisim-sonuc.json'a yazılır.
/// Değiştirdiği her şey geri alınabilir: hizmet (GozcuErisim), WinDivert sürücüsü, Program Files\Gozcu\Erisim ve
/// bağdaştırıcı DNS'i (eski değerler dns-yedek.json'da; Kapat/Kaldır aynen geri koyar).
/// </summary>
public static class AccessAdmin
{
    public const string Flag = "--erisim-yonetici";

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static int Run(string[] args)
    {
        if (args.Length < 4) return 2;
        AppPaths.Root = args[2];
        AccessEngine.ToolsRootOverride = args[3];
        AccessResult result;
        try
        {
            result = !IsAdministrator() ? AccessResult.Fail("Yönetici izni yok.") : args[1] switch
            {
                "ac" => TurnOn(),
                "kapat" => TurnOff(),
                "kaldir" => Uninstall(),
                "baslangic" => ApplyStartup(),
                _ => AccessResult.Fail("Bilinmeyen komut: " + args[1]),
            };
        }
        catch (Exception e)
        {
            Log.Write("erişim yönetici adımı hatası: " + e);
            result = AccessResult.Fail("Beklenmeyen hata: " + e.Message);
        }
        Log.Write($"erişim {args[1]}: {(result.Ok ? "tamam" : "başarısız")} — {result.Message}");
        result.Write(AccessEngine.ResultPath);
        return result.Ok ? 0 : 1;
    }

    static string Winws => Path.Combine(AccessEngine.InstallDir, "winws.exe");

    /// <summary>
    /// Microsoft Defender etkinse YALNIZ motor klasörü için tarama istisnası ekler (yanlış alarmı önler) ve
    /// kullanıcıya gösterilecek notu döner. Defender kapalıysa/başka antivirüs varsa dokunmaz, yalnız bilgilendirir.
    /// </summary>
    static string AntivirusPrepare()
    {
        var (state, detail) = Defender.Status();
        Log.Write($"erişim: Defender durumu {state} ({detail})");
        if (state == Defender.State.Active)
            return Defender.AddExclusion(AccessEngine.InstallDir)
                ? " Windows Defender’da yalnız Gözcü’nün Engelsiz Erişim klasörü taramadan hariç tutuldu."
                : " Not: Windows Defender istisnası eklenemedi; motor engellenirse klasörü elle izin listesine ekle.";
        if (state == Defender.State.ThirdParty)
            return $" Not: {detail}; engellerse şu klasörü kendi antivirüsünde izin listesine ekle: {AccessEngine.InstallDir}.";
        return "";
    }

    /// <summary>
    /// Motoru doğrudan Program Files'a (yalnız yöneticinin yazabildiği, Defender istisnası eklenmiş klasör) indirip doğrular;
    /// hizmet yalnız oradan çalışır (kullanıcı klasöründen değil). Dosyalar antivirüs yüzünden eksik kalırsa DownloadAsync
    /// bunu açıkça söyleyen bir hata döndürür. Hata metni ya da null.
    /// </summary>
    static string? Install()
    {
        if (AccessEngine.VerifyDir(AccessEngine.InstallDir)) return null;
        return AccessEngine.DownloadAsync(AccessEngine.InstallDir).GetAwaiter().GetResult();
    }

    /// <summary>Bağımsız değişkenleri ve gerekli DLL'leri sürücüye dokunmadan sınar (winws süzgeci dosyaya yazıp çıkar).</summary>
    static string? Preflight(string arguments)
    {
        var output = Path.Combine(AccessEngine.InstallDir, "suzgec-sinama.txt");
        try
        {
            File.Delete(output);
            var (code, text) = Run(Winws, $"{arguments} --wf-save=\"{output}\"", 15);
            var ok = code == 0 && File.Exists(output);
            return ok ? null : $"motor ayarı reddetti (kod {code}): {Tail(text)}";
        }
        finally { try { File.Delete(output); } catch { } }
    }

    static string Tail(string text) => text.Length > 300 ? "…" + text[^300..] : text.Trim();

    static AccessResult TurnOn()
    {
        var settings = AccessSettings.Load(AccessEngine.SettingsPath);
        if (settings.Domains().Count == 0) return AccessResult.Fail("Listede site yok: en az birini seç.");
        if (!File.Exists(Path.Combine(Environment.SystemDirectory, "wlanapi.dll")))
            return AccessResult.Fail("Bu Windows’ta kablosuz ağ bileşeni (wlanapi.dll) yok; motor çalışamaz. Windows Server’da “Wireless LAN Service” özelliği kurulmalı.");
        WinService.Stop(AccessCatalog.ServiceName, TimeSpan.FromSeconds(10));

        // Defender/antivirüs yanlış alarmı: yalnız motor klasörü için istisna ekle, sonra motoru DOĞRUDAN oraya indir ve doğrula.
        Directory.CreateDirectory(AccessEngine.InstallDir);
        var antivirusNote = AntivirusPrepare();
        if (Install() is { } installError) return AccessResult.Fail(installError + antivirusNote);

        var dnsNote = "";
        if (settings.EncryptedDns)
        {
            if (DnsSwitch.Apply() is { } dnsError) { DnsSwitch.Restore(); return AccessResult.Fail("Şifreli DNS ayarlanamadı (eski ayar geri kondu): " + dnsError); }
        }
        else DnsSwitch.Restore();

        var candidates = new List<AccessStrategy>();
        if (AccessCatalog.Strategy(settings.Strategy) is { } chosen) candidates.Add(chosen);
        else
        {
            if (AccessCatalog.Strategy(settings.WorkingStrategy) is { } last) candidates.Add(last);
            candidates.AddRange(AccessCatalog.Strategies.Where(s => !candidates.Contains(s)).ToList());
        }

        (AccessStrategy Strategy, Dictionary<string, bool> Probes, int Score)? best = null;
        AccessStrategy? applied = null;
        foreach (var strategy in candidates)
        {
            if (Launch(settings, strategy) is { } launchError) return AccessResult.Fail("Motor başlatılamadı: " + launchError);
            applied = strategy;
            var probes = AccessEngine.ProbeAsync(settings).GetAwaiter().GetResult();
            var targets = probes.Where(p => p.Key != "internet").ToList();
            var score = targets.Count(p => p.Value);
            if (best is null || score > best.Value.Score) best = (strategy, probes, score);
            if (targets.All(p => p.Value)) break;
            Log.Write($"erişim: {strategy.Id} yetmedi — {AccessEngine.Describe(probes)}");
        }
        var final = best!.Value;
        if (applied != final.Strategy && Launch(settings, final.Strategy) is { } relaunchError)
            return AccessResult.Fail("Motor başlatılamadı: " + relaunchError);

        // Güvenlik ağı: şifreli DNS'ten sonra hiçbir yere ulaşılamıyorsa DNS hemen eski hâline döner.
        if (!final.Probes.GetValueOrDefault("internet") && settings.EncryptedDns)
        {
            DnsSwitch.Restore();
            var retry = AccessEngine.ProbeAsync(settings).GetAwaiter().GetResult();
            if (retry.GetValueOrDefault("internet"))
            {
                settings.EncryptedDns = false;
                dnsNote = " Şifreli DNS bu ağda çalışmadı; eski DNS ayarın geri kondu.";
                final = (final.Strategy, retry, retry.Count(p => p.Key != "internet" && p.Value));
            }
        }

        settings.WorkingStrategy = final.Strategy.Id;
        settings.Save(AccessEngine.SettingsPath);
        var allOk = final.Probes.Where(p => p.Key != "internet").All(p => p.Value);
        var summary = AccessEngine.Describe(final.Probes);
        return new AccessResult
        {
            Ok = allOk,
            Strategy = final.Strategy.Id,
            Probes = final.Probes,
            Message = (allOk
                ? $"Açık. Yöntem: {final.Strategy.Title}. {summary}"
                : $"Motor çalışıyor ama engel aşılamadı ({summary}). “Yöntem”den internet sağlayıcını seçip yeniden dene.") + dnsNote + antivirusNote,
        };
    }

    /// <summary>Hizmeti bu yöntemle kurar/günceller ve başlatır; çalışmaya devam ettiğini ve sürücünün yüklendiğini denetler.</summary>
    static string? Launch(AccessSettings settings, AccessStrategy strategy)
    {
        var arguments = AccessCatalog.Arguments(AccessEngine.InstallDir, settings, strategy);
        if (Preflight(arguments) is { } bad) return bad;
        WinService.Stop(AccessCatalog.ServiceName, TimeSpan.FromSeconds(10));
        WinService.CreateOrUpdate(AccessCatalog.ServiceName, AccessCatalog.ServiceTitle, AccessCatalog.ServiceDescription,
            $"\"{Winws}\" {arguments}", settings.StartWithWindows);
        if (WinService.Start(AccessCatalog.ServiceName, TimeSpan.FromSeconds(20)) is { } error) return error;
        Thread.Sleep(1500);
        var service = WinService.Query(AccessCatalog.ServiceName);
        if (service.State != WinService.Running) return $"motor hemen durdu (çıkış kodu {service.ExitCode}); WinDivert sürücüsü yüklenemedi ya da başka bir DPI aracı çalışıyor olabilir.";
        return null;
    }

    static AccessResult TurnOff()
    {
        var stopped = WinService.Stop(AccessCatalog.ServiceName, TimeSpan.FromSeconds(15));
        try { WinService.SetStartType(AccessCatalog.ServiceName, false); } catch (Exception e) { Log.Write("erişim: başlangıç türü: " + e.Message); }
        var dns = DnsSwitch.Restore();
        // Kapalıyken iz bırakma: eklediysek Defender istisnasını da geri al (yoksa dokunmaz).
        if (!Defender.RemoveExclusion(AccessEngine.InstallDir)) Log.Write("erişim: Defender istisnası kaldırılamadı (Kapat)");
        if (!stopped) return AccessResult.Fail("Motor durdurulamadı.");
        return dns is null ? new AccessResult { Ok = true, Message = "Kapalı. DNS ayarın eski hâline döndü." }
            : AccessResult.Fail("Motor durdu ama DNS tam geri alınamadı: " + dns);
    }

    static AccessResult ApplyStartup()
    {
        var settings = AccessSettings.Load(AccessEngine.SettingsPath);
        var service = WinService.Query(AccessCatalog.ServiceName);
        if (!service.Exists) return new AccessResult { Ok = true, Message = "Kaydedildi; bir sonraki Aç’ta uygulanır." };
        WinService.SetStartType(AccessCatalog.ServiceName, settings.StartWithWindows && service.State == WinService.Running);
        return new AccessResult { Ok = true, Message = settings.StartWithWindows ? "Windows açılınca motor kendiliğinden çalışır." : "Windows açılınca motor çalışmaz." };
    }

    static AccessResult Uninstall()
    {
        var off = TurnOff();
        var problems = new List<string>();
        if (!off.Ok && WinService.Query(AccessCatalog.ServiceName).State != WinService.Stopped) problems.Add(off.Message);
        if (!WinService.Delete(AccessCatalog.ServiceName, TimeSpan.FromSeconds(10))) problems.Add("hizmet silinemedi");
        // WinDivert sürücüsü: başka bir DPI aracı (GoodbyeDPI, zapret) kullanıyorsa ona dokunulmaz.
        var others = new[] { "winws", "winws2", "goodbyedpi" }.Sum(n => Process.GetProcessesByName(n).Length);
        if (others == 0)
        {
            WinService.Stop(AccessCatalog.DriverService, TimeSpan.FromSeconds(10));
            if (!WinService.Delete(AccessCatalog.DriverService, TimeSpan.FromSeconds(10))) problems.Add("WinDivert sürücüsü kaldırılamadı");
        }
        if (DnsSwitch.Restore() is { } dns) problems.Add(dns);
        // Defender tarama istisnasını geri al (yalnız motor klasörü; eklenmemişse bir şey yapmaz).
        if (!Defender.RemoveExclusion(AccessEngine.InstallDir)) problems.Add("Defender istisnası kaldırılamadı");
        for (var attempt = 0; attempt < 10 && Directory.Exists(AccessEngine.InstallDir); attempt++)
        {
            try { Directory.Delete(AccessEngine.InstallDir, true); }
            catch { Thread.Sleep(500); }
        }
        var parent = Path.GetDirectoryName(AccessEngine.InstallDir)!;
        try { if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent); } catch { }
        if (Directory.Exists(AccessEngine.InstallDir)) problems.Add("Program Files\\Gozcu\\Erisim silinemedi");
        return problems.Count == 0 ? new AccessResult { Ok = true, Message = "Sistemdeki her şey geri alındı." }
            : AccessResult.Fail("Geri almada sorun: " + string.Join("; ", problems));
    }

    public static (int Code, string Output) Run(string file, string arguments, int timeoutSeconds = 20)
    {
        var start = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutSeconds * 1000))
        {
            try { process.Kill(true); } catch { }
            return (-1, "zaman aşımı");
        }
        return (process.ExitCode, stdout.Result + stderr.Result);
    }
}

/// <summary>Bir bağdaştırıcının Aç'tan önceki DNS ayarı (boş = DHCP'den) ve Gözcü'nün oluşturduğu DoH kayıt anahtarları.</summary>
public sealed class DnsBackupEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string V4 { get; set; } = "";
    public string V6 { get; set; } = "";
    public List<string> CreatedKeys { get; set; } = [];
}

/// <summary>
/// Şifreli DNS: internete çıkan bağdaştırıcıların DNS'i Cloudflare (1.1.1.1 / 1.0.0.1) olur ve Windows 11'in DoH'u
/// (bağdaştırıcıya özel "otomatik şablon") açılır; Windows 10'da DNS yine Cloudflare olur (şifresiz).
/// Önce yedek yazılır, sonra değiştirilir; Restore yedeği aynen geri koyar ve yalnız Gözcü'nün oluşturduğu anahtarları siler.
/// </summary>
public static class DnsSwitch
{
    static readonly string[] V4Servers = ["1.1.1.1", "1.0.0.1"];
    static readonly string[] V6Servers = ["2606:4700:4700::1111", "2606:4700:4700::1001"];
    const string DohRoot = @"SYSTEM\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>İnternete çıkan (ağ geçidi olan) Ethernet / Wi-Fi bağdaştırıcıları.</summary>
    public static List<NetworkInterface> Adapters() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet
                    && n.Supports(NetworkInterfaceComponent.IPv4)
                    && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))
        .ToList();

    public static string ReadNameServer(string family, string id)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{family}\Parameters\Interfaces\{id}");
        return (key?.GetValue("NameServer") as string ?? "").Trim();
    }

    static string[] Split(string value) => value.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static List<DnsBackupEntry> LoadBackup()
    {
        try { return (File.Exists(AccessEngine.DnsBackupPath) ? JsonSerializer.Deserialize<List<DnsBackupEntry>>(File.ReadAllText(AccessEngine.DnsBackupPath)) : null) ?? new List<DnsBackupEntry>(); }
        catch { return new List<DnsBackupEntry>(); }
    }

    static void SaveBackup(List<DnsBackupEntry> backup)
    {
        Directory.CreateDirectory(AccessEngine.InstallDir);
        File.WriteAllText(AccessEngine.DnsBackupPath, JsonSerializer.Serialize(backup, Json));
    }

    static int? IndexOf(string id)
    {
        try
        {
            var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
            return adapter?.GetIPProperties().GetIPv4Properties()?.Index;
        }
        catch { return null; }
    }

    static (int Code, string Output) Netsh(string arguments) => AccessAdmin.Run("netsh.exe", arguments);

    /// <summary>Hata metni ya da null. Yedek, değişiklikten ÖNCE yazılır; zaten yedeklenmiş bağdaştırıcının yedeği ezilmez.</summary>
    public static string? Apply()
    {
        var backup = LoadBackup();
        var adapters = Adapters();
        if (adapters.Count == 0) return "internete bağlı bağdaştırıcı bulunamadı";
        foreach (var adapter in adapters)
        {
            if (backup.Any(b => string.Equals(b.Id, adapter.Id, StringComparison.OrdinalIgnoreCase))) continue;
            backup.Add(new DnsBackupEntry { Id = adapter.Id, Name = adapter.Name, V4 = ReadNameServer("Tcpip", adapter.Id), V6 = ReadNameServer("Tcpip6", adapter.Id) });
        }
        SaveBackup(backup);
        var problems = new List<string>();
        foreach (var adapter in adapters)
        {
            var entry = backup.First(b => string.Equals(b.Id, adapter.Id, StringComparison.OrdinalIgnoreCase));
            foreach (var ip in V4Servers) AddDoh(entry, "Doh", ip);
            foreach (var ip in V6Servers) AddDoh(entry, "Doh6", ip);
            SaveBackup(backup);
            if (IndexOf(adapter.Id) is not { } index) { problems.Add(adapter.Name + ": dizin yok"); continue; }
            var set = Netsh($"interface ipv4 set dnsservers name={index} source=static address={V4Servers[0]} register=primary validate=no");
            Netsh($"interface ipv4 add dnsservers name={index} address={V4Servers[1]} index=2 validate=no");
            // IPv6 kapalı bağdaştırıcıda bu komutlar başarısız olur; önemsiz.
            Netsh($"interface ipv6 set dnsservers name={index} source=static address={V6Servers[0]} register=primary validate=no");
            Netsh($"interface ipv6 add dnsservers name={index} address={V6Servers[1]} index=2 validate=no");
            if (!Split(ReadNameServer("Tcpip", adapter.Id)).Contains(V4Servers[0])) problems.Add($"{adapter.Name}: {set.Output.Trim()}");
        }
        AccessAdmin.Run("ipconfig.exe", "/flushdns");
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <summary>Yalnız eksik olan seviyeleri oluşturur ve kaydeder; kullanıcının kendi DoH ayarı varsa ona dokunmaz.</summary>
    static void AddDoh(DnsBackupEntry entry, string family, string ip)
    {
        string[] levels =
        [
            $@"{DohRoot}\{entry.Id}", $@"{DohRoot}\{entry.Id}\DohInterfaceSettings",
            $@"{DohRoot}\{entry.Id}\DohInterfaceSettings\{family}", $@"{DohRoot}\{entry.Id}\DohInterfaceSettings\{family}\{ip}",
        ];
        var created = new List<string>();
        foreach (var level in levels)
        {
            using var existing = Registry.LocalMachine.OpenSubKey(level);
            if (existing is null) created.Add(level);
        }
        if (!created.Contains(levels[^1])) return;
        using (var key = Registry.LocalMachine.CreateSubKey(levels[^1]))
            key.SetValue("DohFlags", 1L, RegistryValueKind.QWord);
        foreach (var level in created)
            if (!entry.CreatedKeys.Contains(level, StringComparer.OrdinalIgnoreCase)) entry.CreatedKeys.Add(level);
    }

    /// <summary>Yedeği geri koyar ve siler. Hata metni ya da null (yedek yoksa yapılacak bir şey yok).</summary>
    public static string? Restore()
    {
        if (!File.Exists(AccessEngine.DnsBackupPath)) return null;
        var backup = LoadBackup();
        var problems = new List<string>();
        foreach (var entry in backup)
        {
            if (IndexOf(entry.Id) is { } index)
            {
                RestoreFamily("ipv4", index, entry.V4);
                RestoreFamily("ipv6", index, entry.V6);
                if (!SameList(ReadNameServer("Tcpip", entry.Id), entry.V4)) problems.Add(entry.Name + " DNS’i geri konamadı");
            }
            foreach (var key in entry.CreatedKeys.OrderByDescending(k => k.Length))
            {
                try
                {
                    using var open = Registry.LocalMachine.OpenSubKey(key);
                    if (open is not null && open.SubKeyCount == 0)
                    {
                        open.Dispose();
                        Registry.LocalMachine.DeleteSubKey(key, throwOnMissingSubKey: false);
                    }
                }
                catch (Exception e) { problems.Add("kayıt anahtarı silinemedi: " + e.Message); }
            }
        }
        AccessAdmin.Run("ipconfig.exe", "/flushdns");
        if (problems.Count > 0) return string.Join("; ", problems);
        File.Delete(AccessEngine.DnsBackupPath);
        return null;
    }

    static void RestoreFamily(string family, int index, string previous)
    {
        var list = Split(previous);
        if (list.Length == 0) { Netsh($"interface {family} set dnsservers name={index} source=dhcp"); return; }
        Netsh($"interface {family} set dnsservers name={index} source=static address={list[0]} register=primary validate=no");
        for (var i = 1; i < list.Length; i++) Netsh($"interface {family} add dnsservers name={index} address={list[i]} index={i + 1} validate=no");
    }

    public static bool SameList(string a, string b) => Split(a).SequenceEqual(Split(b), StringComparer.OrdinalIgnoreCase);
}
