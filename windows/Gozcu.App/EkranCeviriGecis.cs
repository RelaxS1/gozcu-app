using System.Diagnostics;
using System.Runtime.InteropServices;
using EkranCeviri.Cekirdek;

namespace Gozcu.App;

/// <summary>
/// Ayrı Ekran Çeviri programından (Gözcü'nün eskiden GitHub'dan indirip açtığı <c>EkranCeviri.exe</c>) Gözcü'nün içindeki
/// Ekran Çeviri'ye geçiş. Gözcü açılışında arka planda çalışır:
/// 1. Eski Gözcü klasöründeki <c>EkranCeviri.exe</c> çalışıyorsa kapatır: önce Windows'un oturum kapanırken gönderdiği
///    iletiyle nazikçe (program hafızasını kaydedip kendi kapanır), 6 sn'de kapanmazsa zorla. Başka yerden açılmış ayrı
///    bir Ekran Çeviri'ye dokunmaz (sayfa onu gösterir, kullanıcı isterse kapatır).
/// 2. İLK geçişte ve yeni klasörde ayar yoksa eski programın ayarlarını, yapay zekâ anahtarını (DPAPI, aynı kullanıcı),
///    çeviri hafızasını ve sohbet geçmişini KOPYALAR. Eski veri klasörü silinmez.
/// 3. Eski programın klasörünü ve eski "Gözcü açılınca Ekran Çeviri'yi başlat" ayarını siler.
/// 4. Bildirim metnini bir kez üretir (Shell tepsi balonunda gösterir).
/// Yollar sınama için değiştirilebilir.
/// </summary>
public static class EkranCeviriGecis
{
    public const string ProcessName = "EkranCeviri";
    public const string ExeName = "EkranCeviri.exe";
    const string MarkerName = "gecis-tamam.txt";

    /// <summary>Gözcü'nün eskiden ayrı programı indirdiği klasör.</summary>
    public static string OldToolFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gozcu", "Araclar", "EkranCeviri");
    /// <summary>Ayrı programın veri klasörü (%APPDATA%\EkranCeviri).</summary>
    public static string OldDataFolder { get; set; } = Konum.EskiDizin;
    public static TimeSpan GracefulWait { get; set; } = TimeSpan.FromSeconds(6);
    static string OldStartSetting => Path.Combine(AppPaths.Root, "ekran-ceviri.json");

    /// <param name="Closed">Kapatılan eski süreç sayısı.</param>
    /// <param name="Graceful">Hepsi nazikçe mi kapandı (zorla kapatılan yoksa true).</param>
    /// <param name="Imported">Kopyalanan dosya sayısı.</param>
    public sealed record Result(bool HadOldApp, int Closed, bool Graceful, int Imported, bool KeyImported, bool Removed,
        (string Title, string Body)? Notice);

    public static string MarkerPath(string newFolder) => Path.Combine(newFolder, MarkerName);

    /// <summary>Geçişi yapar (arka plan iş parçacığında çağrılabilir; arayüze dokunmaz).</summary>
    public static Result Run(string newFolder)
    {
        var marker = MarkerPath(newFolder);
        var firstTime = !File.Exists(marker);
        var oldExe = Path.Combine(OldToolFolder, ExeName);
        var hadOldApp = Directory.Exists(OldToolFolder);

        var (closed, graceful) = hadOldApp ? CloseRunning(oldExe) : (0, true);

        var imported = 0;
        var key = false;
        if (firstTime && !File.Exists(Path.Combine(newFolder, "config.json")) && Directory.Exists(OldDataFolder))
            (imported, key) = Import(OldDataFolder, newFolder);

        var removed = hadOldApp && DeleteFolder(OldToolFolder);
        try { if (File.Exists(OldStartSetting)) File.Delete(OldStartSetting); }
        catch (Exception e) { Log.Write("ekran çeviri geçişi: eski başlatma ayarı silinemedi " + e.GetType().Name); }

        (string, string)? notice = null;
        if (firstTime && (hadOldApp || imported > 0))
        {
            var said = new List<string>();
            if (hadOldApp) said.Add(closed > 0 ? "Ayrı Ekran Çeviri programı kapatıldı ve kaldırıldı." : "Ayrı Ekran Çeviri programı kaldırıldı.");
            if (imported > 0) said.Add(key ? "Ayarların ve yapay zekâ anahtarın taşındı." : "Ayarların taşındı.");
            said.Add("Gözcü simgesine sağ tıkla → “Ekranı çevir”, ya da Gözcü’yü aç → Ekran Çeviri.");
            notice = ("Ekran Çeviri artık Gözcü’nün içinde", string.Join(" ", said));
        }
        if (firstTime)
        {
            try
            {
                Directory.CreateDirectory(newFolder);
                File.WriteAllText(marker, $"{DateTime.Now:O} eski program {(hadOldApp ? "vardı" : "yoktu")}, {imported} dosya taşındı\n");
            }
            catch (Exception e) { Log.Write("ekran çeviri geçişi: işaret yazılamadı " + e.GetType().Name); }
        }
        if (hadOldApp || imported > 0)
            Log.Write($"ekran çeviri geçişi: eski program {(hadOldApp ? "vardı" : "yoktu")}, {closed} süreç kapatıldı{(graceful ? "" : " (zorla)")}, " +
                      $"{imported} dosya taşındı{(key ? " (anahtar dâhil)" : "")}, eski klasör {(removed ? "silindi" : hadOldApp ? "silinemedi" : "yoktu")}");
        return new Result(hadOldApp, closed, graceful, imported, key, removed, notice);
    }

    /// <summary>Yalnız verilen yoldaki EkranCeviri.exe süreçlerini kapatır.</summary>
    public static (int Closed, bool Graceful) CloseRunning(string exePath)
    {
        var all = Process.GetProcessesByName(ProcessName);
        var mine = new List<Process>();
        foreach (var p in all)
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }   // erişilemeyen süreç başkasınındır: dokunma
            if (path is not null && SamePath(path, exePath)) mine.Add(p);
            else p.Dispose();
        }
        return mine.Count == 0 ? (0, true) : Close(mine);
    }

    /// <summary>Hangi yoldan açılmış olursa olsun bütün ayrı Ekran Çeviri süreçlerini kapatır (sayfadaki düğme).</summary>
    public static (int Closed, bool Graceful) CloseAllStandalone() => Close(Process.GetProcessesByName(ProcessName).ToList());

    static (int Closed, bool Graceful) Close(List<Process> processes)
    {
        try
        {
            var windows = WindowsOf(processes.Select(p => (uint)p.Id).ToHashSet());
            foreach (var hwnd in windows) SendMessageTimeout(hwnd, WM_QUERYENDSESSION, IntPtr.Zero, ENDSESSION_CLOSEAPP, SMTO_ABORTIFHUNG, 2000, out _);
            foreach (var hwnd in windows) SendMessageTimeout(hwnd, WM_ENDSESSION, new IntPtr(1), ENDSESSION_CLOSEAPP, SMTO_ABORTIFHUNG, 2000, out _);
            var graceful = true;
            var closed = 0;
            foreach (var p in processes)
            {
                try
                {
                    if (!p.WaitForExit(GracefulWait))
                    {
                        graceful = false;
                        p.Kill(entireProcessTree: true);
                        p.WaitForExit(5000);
                    }
                    closed++;
                }
                catch (Exception e) { graceful = false; Log.Write("ekran çeviri geçişi: süreç kapatılamadı " + e.GetType().Name); }
            }
            Log.Write($"ayrı ekran çeviri kapatıldı: {closed} süreç" + (graceful ? "" : " (zorla)"));
            return (closed, graceful);
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    static (int Count, bool Key) Import(string from, string to)
    {
        var count = 0;
        var key = false;
        try { Directory.CreateDirectory(to); }
        catch (Exception e) { Log.Write("ekran çeviri geçişi: klasör açılamadı " + e.GetType().Name); return (0, false); }
        foreach (var name in Konum.TasinanDosyalar)
        {
            var source = Path.Combine(from, name);
            var target = Path.Combine(to, name);
            if (!File.Exists(source) || File.Exists(target)) continue;
            try
            {
                File.Copy(source, target);
                count++;
                if (name == "anahtar.bin") key = true;
            }
            catch (Exception e) { Log.Write($"ekran çeviri geçişi: {name} kopyalanamadı ({e.GetType().Name})"); }
        }
        return (count, key);
    }

    static bool DeleteFolder(string folder)
    {
        for (var attempt = 0; attempt < 6 && Directory.Exists(folder); attempt++)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
        }
        return !Directory.Exists(folder);
    }

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>Sürece ait üst düzey (gizliler dâhil) ve yalnız-ileti pencereleri.</summary>
    public static List<IntPtr> WindowsOf(IReadOnlySet<uint> processIds)
    {
        var found = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (processIds.Contains(pid)) found.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        var after = IntPtr.Zero;
        for (var i = 0; i < 4096; i++)
        {
            after = FindWindowEx(HWND_MESSAGE, after, null, null);
            if (after == IntPtr.Zero) break;
            GetWindowThreadProcessId(after, out var pid);
            if (processIds.Contains(pid)) found.Add(after);
        }
        return found;
    }

    const uint WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016, SMTO_ABORTIFHUNG = 0x0002;
    static readonly IntPtr ENDSESSION_CLOSEAPP = new(0x00000001);
    static readonly IntPtr HWND_MESSAGE = new(-3);
    delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
}
