using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gozcu.App;

/// <summary>
/// Engelsiz Erişim (Mac'teki Engelsiz Erişim'in Windows karşılığı): Türkiye'de engellenen Discord ve Roblox'u açar.
/// Motor: zapret'in Windows sürümü winws (github.com/bol-van/zapret, MIT) + WinDivert sürücüsü. VPN değildir;
/// yalnız listedeki alan adlarına giden bağlantıların ilk paketlerini DPI'ın tanıyamayacağı biçime getirir.
/// Discord sesli sohbetin UDP (IP keşfi / STUN) paketleri de çekirdek süzgeciyle seçilip işlenir.
/// Sabit sürüm + sabit SHA-256: paket yalnız resmî GitHub sürümünden indirilir, her dosya doğrulanır.
/// </summary>
public static class AccessCatalog
{
    public const string Version = "v72.13";
    public const string ZipUrl = "https://github.com/bol-van/zapret/releases/download/v72.13/zapret-v72.13.zip";
    /// <summary>Sürüm sayfasındaki zapret-v72.13.zip özeti (GitHub'ın verdiği "digest" ile aynı).</summary>
    public const string ZipSha256 = "c493e33a0dc4eba23a8686efdaba55f59755ad6ade3564aebd9d13f4c65e2e0c";
    public const string ServiceName = "GozcuErisim";
    public const string ServiceTitle = "Gözcü Engelsiz Erişim";
    public const string ServiceDescription = "Gözcü: engellenen sitelere (Discord, Roblox…) erişim için zapret winws. Gözcü > Engelsiz Erişim > Kaldır ile tamamen silinir.";
    /// <summary>WinDivert'in kendi kurduğu çekirdek sürücü hizmeti.</summary>
    public const string DriverService = "WinDivert";

    /// <summary>(paketteki yol, yerel ad, SHA-256). İkililer sürümün sha256sum.txt dosyasındaki değerlerle aynıdır.</summary>
    public static readonly (string Entry, string Name, string Sha256)[] Files =
    [
        ("zapret-v72.13/binaries/windows-x86_64/winws.exe", "winws.exe", "a14bff1df6234ea555d2e0c61b589f0707c0b12d6c9b7eeccda76012154996e8"),
        ("zapret-v72.13/binaries/windows-x86_64/WinDivert.dll", "WinDivert.dll", "c1e060ee19444a259b2162f8af0f3fe8c4428a1c6f694dce20de194ac8d7d9a2"),
        ("zapret-v72.13/binaries/windows-x86_64/WinDivert64.sys", "WinDivert64.sys", "8da085332782708d8767bcace5327a6ec7283c17cfb85e40b03cd2323a90ddc2"),
        ("zapret-v72.13/binaries/windows-x86_64/cygwin1.dll", "cygwin1.dll", "103104a52e5293ce418944725df19e2bf81ad9269b9a120d71d39028e821499b"),
        ("zapret-v72.13/init.d/windivert.filter.examples/windivert_part.discord_media.txt", "windivert_part.discord_media.txt", "ea0253e1ad6c435862f48b422fd2196c97e32570226aae0ddd4fbe79aa56ba52"),
        ("zapret-v72.13/init.d/windivert.filter.examples/windivert_part.stun.txt", "windivert_part.stun.txt", "3354ee5db83b9bfd211596977dd5fca371827a3641707b7d6752ab65b4b6a445"),
        ("zapret-v72.13/init.d/windivert.filter.examples/windivert_part.quic_initial_ietf.txt", "windivert_part.quic_initial_ietf.txt", "114702cd32fcdd5b9caef1506c7f4a9cb82cf62c26d29ee75595ccfdb0cad3a2"),
        ("zapret-v72.13/docs/LICENSE.txt", "LICENSE-zapret.txt", "dcf5abd3e5d876c1065982871c0cec7368c0e61fc795c541798729516bb6b54f"),
    ];

    public static readonly string[] DiscordDomains =
    [
        "discord.com", "discord.gg", "discord.media", "discord.net", "discord.co", "discord.gift", "discord.new", "discord.dev",
        "discord.store", "discordapp.com", "discordapp.net", "discordcdn.com", "discordstatus.com", "dis.gd",
    ];

    public static readonly string[] RobloxDomains = ["roblox.com", "rbxcdn.com", "rbxinfra.com", "rbxinfra.net", "rbxtrk.com", "robloxlabs.com", "rbx.com"];

    /// <summary>
    /// TLS (443) için yöntemler. Türk ISS'lerinde çalıştığı bilinen ayarlar (SplitWire-Turkey / zapret-win-turkey ön ayarları);
    /// ilki Mac'te Discord + Roblox'u açan yöntemin (SNI'yı küçük parçalara bölme, sahte paket yok) karşılığıdır.
    /// "Otomatik" bu sırayla dener ve Discord/Roblox'a gerçekten ulaşılan ilkini seçer.
    /// </summary>
    public static readonly AccessStrategy[] Strategies =
    [
        new("bol", "Bölme (sahte paket yok)", "--dpi-desync=multisplit --dpi-desync-split-pos=1,sniext+1,host+1,midsld,endhost-1"),
        new("tt", "Türk Telekom / Türksat Kablonet", "--dpi-desync=fake --dpi-desync-ttl=4"),
        new("sol", "Superonline", "--dpi-desync=fake --dpi-desync-fooling=md5sig"),
        new("vf", "Vodafone", "--dpi-desync=fake,multisplit --dpi-desync-fooling=badseq --dpi-desync-split-pos=1,midsld"),
        new("tt3", "Türk Telekom (alternatif)", "--dpi-desync=fake --dpi-desync-ttl=3"),
        new("sol3", "Superonline (alternatif)", "--dpi-desync=fake --dpi-desync-fooling=md5sig --dpi-desync-ttl=3"),
        new("mobil", "Turkcell / Vodafone mobil", "--dpi-desync=fake --dpi-desync-ttl=1 --dpi-desync-autottl=3"),
        new("ttmobil", "Türk Telekom mobil", "--dpi-desync=fake --dpi-desync-ttl=5"),
    ];

    public const string Automatic = "otomatik";

    public static AccessStrategy? Strategy(string? id) => Strategies.FirstOrDefault(s => s.Id == id);

    static readonly Regex DomainPattern = new(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9-]{0,61}[a-z0-9]$", RegexOptions.CultureInvariant);

    /// <summary>Kullanıcının yazdığı adresi alan adına çevirir ("https://www.ornek.com/x" → "www.ornek.com"); geçersizse null.
    /// Komut satırına giden tek kullanıcı girdisi budur: yalnız harf, rakam, tire ve nokta geçer.</summary>
    public static string? NormalizeDomain(string? raw)
    {
        var text = (raw ?? "").Trim().ToLowerInvariant();
        var scheme = text.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) text = text[(scheme + 3)..];
        var cut = text.IndexOfAny(new[] { '/', '?', '#', ':' });
        if (cut >= 0) text = text[..cut];
        if (text.StartsWith("*.", StringComparison.Ordinal)) text = text[2..];
        text = text.TrimEnd('.');
        try { if (text.Any(c => c > 127)) text = new IdnMapping().GetAscii(text); }
        catch (ArgumentException) { return null; }
        return DomainPattern.IsMatch(text) ? text : null;
    }

    /// <summary>winws bağımsız değişkenleri. Tüm yollar Program Files'taki kurulum klasörüne çıkar.</summary>
    public static string Arguments(string dir, AccessSettings settings, AccessStrategy strategy)
    {
        var domains = string.Join(",", settings.Domains());
        string Part(string name) => $"--wf-raw-part=@\"{Path.Combine(dir, name)}\"";
        var parts = new List<string> { "--wf-tcp=80,443", Part("windivert_part.quic_initial_ietf.txt") };
        if (settings.Discord)
        {
            parts.Add(Part("windivert_part.discord_media.txt"));
            parts.Add(Part("windivert_part.stun.txt"));
        }
        parts.Add($"--filter-tcp=80,443 --hostlist-domains={domains} {strategy.Args}");
        parts.Add($"--new --filter-l7=quic --hostlist-domains={domains} --dpi-desync=fake --dpi-desync-repeats=6");
        // Discord sesli sohbet: IP keşfi ve STUN paketleri (Roblox'un oyun UDP'sine dokunulmaz; çekirdek süzgeci yalnız bunları seçer).
        if (settings.Discord) parts.Add("--new --filter-l7=discord,stun --dpi-desync=fake --dpi-desync-repeats=6");
        return string.Join(" ", parts);
    }
}

public sealed record AccessStrategy(string Id, string Title, string Args);

/// <summary>Sayfanın ayarları: kendi dosyası (AppPaths.Root\erisim.json); Gözcü'nün genel ayarlarına dokunmaz.</summary>
public sealed class AccessSettings
{
    public bool Discord { get; set; } = true;
    public bool Roblox { get; set; } = true;
    public List<string> ExtraDomains { get; set; } = [];
    /// <summary>"otomatik" ya da AccessCatalog.Strategies içindeki bir kimlik.</summary>
    public string Strategy { get; set; } = AccessCatalog.Automatic;
    /// <summary>Son açılışta Discord/Roblox'a ulaşılan yöntem (otomatik aramada önce o denenir).</summary>
    public string? WorkingStrategy { get; set; }
    /// <summary>Operatör DNS'i engelli adresleri yanlış yere yönlendirir: Aç'ta bağdaştırıcı DNS'i Cloudflare + DoH olur, Kapat'ta eskisi geri gelir.</summary>
    public bool EncryptedDns { get; set; } = true;
    public bool StartWithWindows { get; set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AccessSettings Load(string path)
    {
        try { return (File.Exists(path) ? JsonSerializer.Deserialize<AccessSettings>(File.ReadAllText(path)) : null) ?? new AccessSettings(); }
        catch { return new AccessSettings(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>Motora verilecek alan adları (doğrulanmış, tekrarsız).</summary>
    public List<string> Domains()
    {
        var list = new List<string>();
        if (Discord) list.AddRange(AccessCatalog.DiscordDomains);
        if (Roblox) list.AddRange(AccessCatalog.RobloxDomains);
        foreach (var extra in ExtraDomains) if (AccessCatalog.NormalizeDomain(extra) is { } d) list.Add(d);
        return list.Distinct(StringComparer.Ordinal).ToList();
    }
}

/// <summary>Yönetici adımının sonucu (yükseltilmiş süreç dosyaya yazar, sayfa okur).</summary>
public sealed class AccessResult
{
    public bool Ok { get; set; }
    public string Message { get; set; } = "";
    public string? Strategy { get; set; }
    public Dictionary<string, bool> Probes { get; set; } = new();

    public static AccessResult Fail(string message) => new() { Message = message };

    public void Write(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this));
        }
        catch (Exception e) { Log.Write("erişim sonucu yazılamadı: " + e.Message); }
    }

    public static AccessResult? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<AccessResult>(File.ReadAllText(path)) : null; }
        catch { return null; }
    }
}

public sealed record AccessStatus(bool Supported, bool Downloaded, bool ServiceExists, bool Running, bool AutoStart, bool DnsApplied, bool Installed, string? OtherTool);

/// <summary>Sayfanın (yönetici olmayan) tarafı: indir + doğrula, durum, yönetici adımını başlat, bağlantı sına.</summary>
public sealed class AccessEngine
{
    /// <summary>Sınama, indirilen motoru kendi klasörüne koyar.</summary>
    public static string? ToolsRootOverride { get; set; }
    public static string ToolsRoot => ToolsRootOverride
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gozcu", "Araclar");
    public static string EngineDir => Path.Combine(ToolsRoot, "zapret-" + AccessCatalog.Version);
    public static string SettingsPath => Path.Combine(AppPaths.Root, "erisim.json");
    public static string ResultPath => Path.Combine(AppPaths.Root, "erisim-sonuc.json");
    /// <summary>Hizmet LocalSystem olarak çalışır: ikilileri yalnız yöneticinin yazabildiği yerden çalıştırılır (kullanıcı klasöründen değil).</summary>
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Gozcu", "Erisim");
    public static string DnsBackupPath => Path.Combine(InstallDir, "dns-yedek.json");

    /// <summary>WinDivert'in imzalı ARM64 sürücüsü yok; ARM işlemcili Windows'ta çalışmaz.</summary>
    public static bool Supported => RuntimeInformation.OSArchitecture == Architecture.X64;

    public AccessSettings Settings { get; private set; } = AccessSettings.Load(SettingsPath);
    public void SaveSettings() => Settings.Save(SettingsPath);
    public void ReloadSettings() => Settings = AccessSettings.Load(SettingsPath);

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public static bool VerifyDir(string dir)
    {
        try { return AccessCatalog.Files.All(f => File.Exists(Path.Combine(dir, f.Name)) && Sha256(Path.Combine(dir, f.Name)) == f.Sha256); }
        catch { return false; }
    }

    public static bool Downloaded => AccessCatalog.Files.All(f => File.Exists(Path.Combine(InstallDir, f.Name)));

    public AccessStatus Status()
    {
        var service = WinService.Query(AccessCatalog.ServiceName);
        var running = service.State == WinService.Running;
        string? other = null;
        try
        {
            if (IsRunning("goodbyedpi")) other = "GoodbyeDPI";
            else if (!running && IsRunning("winws")) other = "zapret (winws)";
            else if (IsRunning("winws2")) other = "zapret2 (winws2)";
        }
        catch { }
        return new AccessStatus(Supported, Downloaded, service.Exists, running, service.AutoStart, File.Exists(DnsBackupPath), Directory.Exists(InstallDir), other);
    }

    /// <summary>Sayfa 4 sn'de bir sorar: Process nesneleri (her biri bir çekirdek tutamacı) beklenmeden bırakılsın.</summary>
    static bool IsRunning(string name)
    {
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>
    /// Motoru resmî GitHub sürümünden DOĞRUDAN <paramref name="targetDir"/> klasörüne indirir ve paketin + her dosyanın
    /// SHA-256'sını orada denetler. Gerçek akışta targetDir = InstallDir (Program Files, yalnız yönetici yazabilir ve
    /// Defender istisnası eklenmiş): böylece ikililer kullanıcı alanına inmez, antivirüs yanlış alarmı önlenir. Hata metni ya da null.
    /// </summary>
    public static async Task<string?> DownloadAsync(string targetDir, Action<string>? progress = null)
    {
        if (!Supported) return "ARM işlemcili Windows desteklenmiyor (WinDivert sürücüsünün imzalı ARM sürümü yok).";
        if (VerifyDir(targetDir)) return null;
        Directory.CreateDirectory(targetDir);
        // Zip de hedef (istisna eklenmiş) klasöre iner: paketin kendisi de Defender yanlış alarmına takılmasın.
        var zip = Path.Combine(targetDir, $"zapret-{AccessCatalog.Version}.zip.indiriliyor");
        try
        {
            progress?.Invoke("Motor indiriliyor (yaklaşık 8 MB, GitHub’daki resmî sürüm)…");
            using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Gozcu");
                using var response = await client.GetAsync(AccessCatalog.ZipUrl, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var file = File.Create(zip);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    total += read;
                    if (total > 64_000_000) return "İndirilen dosya beklenenden büyük; durduruldu ve silindi.";
                    await file.WriteAsync(buffer.AsMemory(0, read));
                }
            }
            progress?.Invoke("SHA-256 doğrulanıyor…");
            if (Sha256(zip) != AccessCatalog.ZipSha256) return "İndirilen paket doğrulanamadı (SHA-256 uyuşmuyor); kullanılmadı ve silindi.";
            // Paket buraya kadar doğru indi. Bundan sonra bir dosya kaybolur/doğrulanamazsa neden paket değil,
            // büyük olasılıkla antivirüs (çoğunlukla Windows Defender) winws.exe / WinDivert'i yanlışlıkla karantinaya almasıdır.
            try
            {
                using (var archive = ZipFile.OpenRead(zip))
                {
                    foreach (var f in AccessCatalog.Files)
                    {
                        var entry = archive.GetEntry(f.Entry) ?? throw new InvalidDataException(f.Entry + " pakette yok");
                        entry.ExtractToFile(Path.Combine(targetDir, f.Name), overwrite: true);
                    }
                }
                if (!VerifyDir(targetDir)) throw new IOException("çıkan dosyalar doğrulanamadı");
            }
            catch (Exception e)
            {
                Log.Write("erişim: motor dosyaları kaydedilemedi (muhtemelen antivirüs): " + e.Message);
                return "Motor dosyaları Gözcü’nün klasörüne kaydedilemedi — büyük olasılıkla bir antivirüs (çoğunlukla Windows Defender) " +
                       "winws.exe / WinDivert’i YANLIŞLIKLA karantinaya aldı (bilinen yanlış alarm, zararlı değil). " +
                       $"Güvenlik yazılımında şu klasöre izin verip yeniden dene: {targetDir}";
            }
            Log.Write($"erişim: zapret {AccessCatalog.Version} indirildi ve doğrulandı → {targetDir}");
            return null;
        }
        catch (Exception e)
        {
            Log.Write("erişim: indirme hatası: " + e.Message);
            return "Motor indirilemedi: " + e.Message;
        }
        finally
        {
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
        }
    }

    static string Quote(string path) => "\"" + Path.TrimEndingDirectorySeparator(path) + "\"";

    /// <summary>
    /// Yönetici adımı: Gözcü kendini "--erisim-yonetici" ile yönetici olarak (UAC onayı) başlatır ve bitmesini bekler.
    /// Ayar ve indirme klasörü açıkça verilir (başka bir yönetici hesabıyla onaylanırsa da doğru klasör kullanılır).
    /// </summary>
    public async Task<AccessResult> AdminAsync(string command)
    {
        try { File.Delete(ResultPath); } catch { }
        var start = new ProcessStartInfo(Environment.ProcessPath ?? "Gozcu.exe",
            $"{AccessAdmin.Flag} {command} {Quote(AppPaths.Root)} {Quote(ToolsRoot)}")
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
        };
        Process? process;
        try { process = Process.Start(start); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return AccessResult.Fail("Yönetici izni verilmedi; hiçbir ayar değişmedi.");
        }
        catch (Exception e) { return AccessResult.Fail("Yönetici adımı başlatılamadı: " + e.Message); }
        if (process is null) return AccessResult.Fail("Yönetici adımı başlatılamadı.");
        using (process)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { return AccessResult.Fail("Yönetici adımı 5 dakikada bitmedi."); }
            var result = AccessResult.Read(ResultPath)
                ?? new AccessResult { Ok = process.ExitCode == 0, Message = process.ExitCode == 0 ? "Tamam." : $"Yönetici adımı başarısız (kod {process.ExitCode})." };
            ReloadSettings();
            return result;
        }
    }

    /// <summary>Kaldır: sistemdeki her şeyi (yönetici adımıyla) geri alır, sonra indirilen motoru ve sayfa ayarlarını siler.</summary>
    public async Task<AccessResult> UninstallAsync()
    {
        var status = Status();
        var result = status.ServiceExists || status.Installed || status.DnsApplied
            ? await AdminAsync("kaldir")
            : new AccessResult { Ok = true, Message = "Sistemde değiştirilmiş bir şey yoktu." };
        if (!result.Ok) return result;
        try
        {
            if (Directory.Exists(EngineDir)) Directory.Delete(EngineDir, true);
            if (Directory.Exists(ToolsRoot) && !Directory.EnumerateFileSystemEntries(ToolsRoot).Any()) Directory.Delete(ToolsRoot);
            File.Delete(SettingsPath);
            File.Delete(ResultPath);
        }
        catch (Exception e) { return AccessResult.Fail("Sistem geri alındı ama indirilen dosyalar silinemedi: " + e.Message); }
        Settings = new AccessSettings();
        result.Message = "Her şey geri alındı: hizmet, WinDivert sürücüsü, DNS ayarı ve indirilen motor silindi.";
        return result;
    }

    /// <summary>Gerçek bağlantı: listedeki sitelere TLS el sıkışması + HTTP yanıtı alınabiliyor mu (yanıtın kendisi okunmaz).</summary>
    public static async Task<Dictionary<string, bool>> ProbeAsync(AccessSettings settings)
    {
        var targets = new List<(string Name, string Url)> { ("internet", "http://www.msftconnecttest.com/connecttest.txt") };
        if (settings.Discord) targets.Add(("discord.com", "https://discord.com/api/v10/gateway"));
        if (settings.Roblox) targets.Add(("roblox.com", "https://www.roblox.com/"));
        foreach (var extra in settings.ExtraDomains.Select(AccessCatalog.NormalizeDomain).OfType<string>().Take(3))
            targets.Add((extra, $"https://{extra}/"));
        var results = await Task.WhenAll(targets.Select(async t => (t.Name, Ok: await ReachAsync(t.Url))));
        var map = new Dictionary<string, bool>();
        foreach (var (name, ok) in results) map[name] = ok;
        return map;
    }

    static async Task<bool> ReachAsync(string url)
    {
        // Her sınama yeni bağlantı açar (havuzdaki eski bağlantı yanlış "ulaşılıyor" demesin).
        using var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(6), PooledConnectionLifetime = TimeSpan.Zero, AllowAutoRedirect = false, UseProxy = false,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            return true;
        }
        catch { return false; }
    }

    public static string Describe(Dictionary<string, bool> probes) =>
        string.Join(" · ", probes.Where(p => p.Key != "internet").Select(p => $"{p.Key} {(p.Value ? "✓" : "✗")}"));
}

/// <summary>Windows hizmet denetimi (advapi32). Durum okuma yönetici istemez; oluşturma/başlatma/silme ister.</summary>
public static class WinService
{
    public const uint Stopped = 1, StartPending = 2, StopPending = 3, Running = 4;
    const uint ScManagerConnect = 0x0001, ScManagerCreate = 0x0002;
    const uint QueryConfig = 0x0001, ChangeConfig = 0x0002, QueryStatus = 0x0004, StartAccess = 0x0010, StopAccess = 0x0020, DeleteAccess = 0x10000;
    const uint OwnProcess = 0x10, AutoStartType = 2, DemandStartType = 3, ErrorNormal = 1, NoChange = 0xFFFFFFFF;
    const int ErrorAlreadyRunning = 1056, ErrorNotActive = 1062;

    public readonly record struct Info(bool Exists, uint State, bool AutoStart, uint ExitCode, uint SpecificExitCode);

    [StructLayout(LayoutKind.Sequential)]
    struct ServiceStatus { public uint Type, State, ControlsAccepted, Win32ExitCode, SpecificExitCode, CheckPoint, WaitHint; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ServiceDescriptionInfo { public string Description; }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenSCManagerW")]
    static extern IntPtr OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenServiceW")]
    static extern IntPtr OpenService(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateServiceW")]
    static extern IntPtr CreateService(IntPtr manager, string name, string display, uint access, uint type, uint start, uint errorControl,
        string path, string? group, IntPtr tag, string? dependencies, string? user, string? password);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "ChangeServiceConfigW")]
    static extern bool ChangeServiceConfig(IntPtr service, uint type, uint start, uint errorControl, string? path, string? group,
        IntPtr tag, string? dependencies, string? user, string? password, string? display);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "ChangeServiceConfig2W")]
    static extern bool ChangeServiceConfig2(IntPtr service, uint level, ref ServiceDescriptionInfo info);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "StartServiceW")]
    static extern bool StartService(IntPtr service, int argc, IntPtr argv);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool ControlService(IntPtr service, uint control, out ServiceStatus status);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryServiceConfigW")]
    static extern bool QueryServiceConfig(IntPtr service, IntPtr buffer, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CloseServiceHandle(IntPtr handle);

    /// <summary>Hizmeti açıp işlemi yapar; hizmet yoksa false.</summary>
    static bool With(string name, uint managerAccess, uint access, Action<IntPtr> action)
    {
        var manager = OpenSCManager(null, null, managerAccess);
        if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Hizmet yöneticisi açılamadı");
        try
        {
            var service = OpenService(manager, name, access);
            if (service == IntPtr.Zero) return false;
            try { action(service); }
            finally { CloseServiceHandle(service); }
            return true;
        }
        finally { CloseServiceHandle(manager); }
    }

    public static Info Query(string name)
    {
        var info = default(Info);
        try
        {
            With(name, ScManagerConnect, QueryStatus | QueryConfig, service =>
            {
                QueryServiceStatus(service, out var status);
                var auto = false;
                QueryServiceConfig(service, IntPtr.Zero, 0, out var needed);
                if (needed > 0)
                {
                    var buffer = Marshal.AllocHGlobal(needed);
                    try { if (QueryServiceConfig(service, buffer, needed, out _)) auto = (uint)Marshal.ReadInt32(buffer, 4) == AutoStartType; }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
                info = new Info(true, status.State, auto, status.Win32ExitCode, status.SpecificExitCode);
            });
        }
        catch (Win32Exception) { }
        return info;
    }

    public static void CreateOrUpdate(string name, string display, string description, string binaryPath, bool autoStart)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect | ScManagerCreate);
        if (manager == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Hizmet yöneticisi açılamadı");
        try
        {
            const uint access = QueryConfig | ChangeConfig | QueryStatus | StartAccess | StopAccess | DeleteAccess;
            var start = autoStart ? AutoStartType : DemandStartType;
            var service = OpenService(manager, name, access);
            if (service == IntPtr.Zero)
            {
                service = CreateService(manager, name, display, access, OwnProcess, start, ErrorNormal, binaryPath, null, IntPtr.Zero, null, null, null);
                if (service == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Hizmet oluşturulamadı");
            }
            else if (!ChangeServiceConfig(service, NoChange, start, NoChange, binaryPath, null, IntPtr.Zero, null, null, null, display))
            {
                var error = Marshal.GetLastWin32Error();
                CloseServiceHandle(service);
                throw new Win32Exception(error, "Hizmet ayarlanamadı");
            }
            var text = new ServiceDescriptionInfo { Description = description };
            ChangeServiceConfig2(service, 1, ref text);
            CloseServiceHandle(service);
        }
        finally { CloseServiceHandle(manager); }
    }

    public static void SetStartType(string name, bool autoStart) =>
        With(name, ScManagerConnect, ChangeConfig, service =>
        {
            if (!ChangeServiceConfig(service, NoChange, autoStart ? AutoStartType : DemandStartType, NoChange, null, null, IntPtr.Zero, null, null, null, null))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Başlangıç türü değiştirilemedi");
        });

    /// <summary>Başlatır ve çalışır duruma gelmesini bekler. Hata metni ya da null.</summary>
    public static string? Start(string name, TimeSpan timeout)
    {
        string? error = null;
        var exists = With(name, ScManagerConnect, StartAccess | QueryStatus, service =>
        {
            if (!StartService(service, 0, IntPtr.Zero))
            {
                var code = Marshal.GetLastWin32Error();
                if (code != ErrorAlreadyRunning) { error = new Win32Exception(code).Message + $" ({code})"; return; }
            }
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                QueryServiceStatus(service, out var status);
                if (status.State == Running) return;
                if (status.State == Stopped) { error = $"hizmet durdu (çıkış kodu {status.Win32ExitCode})"; return; }
                Thread.Sleep(200);
            }
            error = "hizmet zamanında başlamadı";
        });
        return exists ? error : "hizmet yok";
    }

    /// <summary>Durdurur ve durmasını bekler (yoksa ya da zaten durmuşsa true).</summary>
    public static bool Stop(string name, TimeSpan timeout)
    {
        var stopped = true;
        try
        {
            With(name, ScManagerConnect, StopAccess | QueryStatus, service =>
            {
                QueryServiceStatus(service, out var current);
                if (current.State == Stopped) return;
                if (!ControlService(service, 1, out _) && Marshal.GetLastWin32Error() != ErrorNotActive) { stopped = false; return; }
                var until = DateTime.UtcNow + timeout;
                while (DateTime.UtcNow < until)
                {
                    QueryServiceStatus(service, out var status);
                    if (status.State == Stopped) return;
                    Thread.Sleep(200);
                }
                stopped = false;
            });
        }
        catch (Win32Exception) { stopped = false; }
        return stopped;
    }

    /// <summary>Siler ve kaydın gerçekten kalktığını bekler (yoksa true).</summary>
    public static bool Delete(string name, TimeSpan timeout)
    {
        try { With(name, ScManagerConnect, DeleteAccess, service => DeleteService(service)); }
        catch (Win32Exception) { return false; }
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            if (!Query(name).Exists) return true;
            Thread.Sleep(250);
        }
        return !Query(name).Exists;
    }
}
