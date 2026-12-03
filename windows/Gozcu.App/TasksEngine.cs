using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Gozcu.App;

// Mac Gözcü'deki Görev Yöneticisi'nin (Store + ProcessScanner + ProcessActions + SystemScanner) Windows karşılığı.
// Süreçler tek sistem çağrısıyla okunur (NtQuerySystemInformation: Görev Yöneticisi'nin kullandığı yol): her 2 sn'de bir çağrı,
// sürece tutamaç açılmadan RAM (özel çalışma kümesi), CPU süresi, üst süreç ve oturum gelir. Yol/kritik bayrağı yalnız yeni görülen
// süreç için bir kez okunur. Sistem ayarına kendiliğinden dokunulmaz; kapatma ve başlangıç öğesi değişikliği yalnız düğmeyle olur.

public enum TaskKind { App, Installed, System }

/// <summary>Bir satır: pencereli bir uygulama (alt süreçleriyle) ya da bir süreç ağacı.</summary>
public sealed class TaskGroup
{
    public required string Id { get; init; }
    public string Name { get; set; } = "";
    public string Detail { get; set; } = "";
    /// <summary>Temsilci çalıştırılabilir dosya (yoksa boş).</summary>
    public string Path { get; set; } = "";
    public string SearchText { get; set; } = "";
    public List<int> Pids { get; } = [];
    /// <summary>pid → oluşturulma zamanı: kapatırken PID başka sürece geçmişse dokunulmaz.</summary>
    public Dictionary<int, long> Created { get; } = [];
    public ulong MemBytes { get; set; }
    public double Cpu { get; set; }
    public double Gpu { get; set; }
    public TaskKind Kind { get; set; }
    /// <summary>En az bir süreç başka oturumda/kullanıcıda ya da yolu okunamıyor → kapatmak yönetici izni ister.</summary>
    public bool NeedsAdmin { get; set; }
    /// <summary>Kapatılması oturumu düşüren/sistemi kilitleyen Windows çekirdek süreci.</summary>
    public bool Protected { get; set; }
    public ImageSource? Icon { get; set; }
}

public sealed class TaskSystemStats
{
    public ulong MemUsed { get; set; }
    public ulong MemTotal { get; set; }
    /// <summary>0–100, tüm çekirdekler.</summary>
    public double Cpu { get; set; }
    /// <summary>0–100; okunamazsa null.</summary>
    public double? Gpu { get; set; }
    public double MemFraction => MemTotal == 0 ? 0 : Math.Min(1, (double)MemUsed / MemTotal);
}

public sealed class TaskSnapshot
{
    public List<TaskGroup> Apps { get; } = [];
    public List<TaskGroup> Installed { get; } = [];
    public List<TaskGroup> System { get; } = [];
    public int Total { get; set; }
    public HashSet<string> AllPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    public TaskSystemStats Stats { get; set; } = new();
    public DateTimeOffset TakenAt { get; set; }
    public IEnumerable<TaskGroup> All => Apps.Concat(Installed).Concat(System);
    public static TaskSnapshot Empty { get; } = new();
}

/// <summary>Ham süreç kaydı (bir örnekleme anı).</summary>
public sealed record TaskProc(int Pid, int ParentPid, long CreateTime, long CpuTime, ulong PrivateBytes, int Session,
    string Image, string? Path, bool Critical, string? CommandLine);

public static class TaskFormat
{
    static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static string Bytes(ulong b)
    {
        var gb = b / 1_073_741_824.0;
        if (gb >= 1) return gb.ToString("0.00", Tr) + " GB";
        var mb = b / 1_048_576.0;
        return mb >= 10 ? mb.ToString("0", Tr) + " MB" : mb.ToString("0.0", Tr) + " MB";
    }

    public static string Gigabytes(ulong b) => (b / 1_073_741_824.0).ToString("0.0", Tr);

    public static string Percent(double v) => v > 0 && v < 1 ? "%<1" : "%" + ((int)Math.Round(v)).ToString(Tr);
}

/// <summary>Süreçleri satırlara toplar (Mac Grouper'ın Windows uyarlaması). Saf: yalnız verilen kayıtlarla çalışır.</summary>
public static class TaskGrouper
{
    /// <summary>Kapatılması oturumu düşüren ya da sistemi kararsızlaştıran süreçler (yalnız System32'deyse ya da yolu okunamıyorsa).</summary>
    public static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Secure System", "Registry", "Memory Compression", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe",
        "services.exe", "lsass.exe", "LsaIso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "MsMpEng.exe",
    };

    static readonly HashSet<string> Interpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "powershell.exe", "pwsh.exe", "cmd.exe", "wscript.exe", "cscript.exe", "node.exe", "python.exe", "pythonw.exe", "py.exe",
        "pyw.exe", "java.exe", "javaw.exe", "ruby.exe", "perl.exe", "php.exe", "deno.exe", "bun.exe", "bash.exe", "mshta.exe",
    };

    public static readonly string WindowsDir = WithSlash(Environment.GetFolderPath(Environment.SpecialFolder.Windows) is { Length: > 0 } w ? w : @"C:\Windows");
    static readonly string System32 = WithSlash(System.IO.Path.Combine(WindowsDir, "System32"));
    static string WithSlash(string p) => p.TrimEnd('\\') + "\\";

    public static bool IsInterpreter(string image) => Interpreters.Contains(image) || image.StartsWith("python3", StringComparison.OrdinalIgnoreCase);

    /// <summary>Windows'un kendi parçası mı? Windows klasöründeki genel araçlar (powershell, cmd…) kullanıcının oturumunda
    /// çalışıyorsa kullanıcının betiğidir, sistem süreci değil (Mac: /bin/bash kullanıcı adına çalışıyorsa yüklü sayılır).</summary>
    public static bool IsSystem(TaskProc p, int mySession)
    {
        if (p.Pid <= 4 || p.Path is null) return true;
        if (!p.Path.StartsWith(WindowsDir, StringComparison.OrdinalIgnoreCase)) return false;
        return !(IsInterpreter(p.Image) && p.Session == mySession);
    }

    public static bool IsProtected(TaskProc p) =>
        p.Critical || p.Pid <= 4 || (ProtectedNames.Contains(p.Image) && (p.Path is null || p.Path.StartsWith(System32, StringComparison.OrdinalIgnoreCase)));

    static bool IsShell(TaskProc p) => string.Equals(p.Image, "explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Yorumlayıcı sürecinde asıl işi anlatan argüman: betik adı / modül / komut.</summary>
    public static string? ScriptLabel(IReadOnlyList<string> args)
    {
        if (args.Count < 2) return null;
        var rest = args.Skip(1).ToList();
        static bool Is(string a, params string[] names) => names.Any(n => string.Equals(a, n, StringComparison.OrdinalIgnoreCase));
        for (var i = 0; i < rest.Count - 1; i++)
        {
            if (Is(rest[i], "-m")) return rest[i + 1];
            if (Is(rest[i], "-c", "/c", "/k", "-command")) return Short(string.Join(' ', rest.Skip(i + 1)));
            if (Is(rest[i], "-file", "-f")) return FileName(rest[i + 1]);
        }
        var first = rest.FirstOrDefault(a => !a.StartsWith('-') && !a.StartsWith('/'));
        if (first is null) return null;
        return first.Contains('\\') || first.Contains('/') ? FileName(first) : Short(first);
    }

    static string Short(string s) => s.Length > 48 ? s[..48] : s;
    static string FileName(string s) => System.IO.Path.GetFileName(s.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : s;

    public static string Tilde(string path, string home) =>
        home.Length > 0 && path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + path[home.Length..] : path;

    public static TaskSnapshot Group(
        IReadOnlyList<TaskProc> procs,
        IReadOnlyDictionary<int, List<string>> appWindows,
        IReadOnlyDictionary<int, double> cpu,
        IReadOnlyDictionary<int, double> gpu,
        int myPid,
        int mySession,
        Func<string, string> displayName,
        Func<string, IReadOnlyList<string>> splitArgs,
        string home)
    {
        var snap = new TaskSnapshot { Total = procs.Count, TakenAt = DateTimeOffset.Now };
        var byPid = new Dictionary<int, TaskProc>();
        foreach (var p in procs)
        {
            byPid[p.Pid] = p;
            if (p.Path is not null) snap.AllPaths.Add(p.Path);
        }

        bool Boundary(TaskProc p) => p.Pid <= 4 || p.Pid == myPid || IsShell(p) || IsSystem(p, mySession);
        // Üst süreç gerçekten o mu? Windows PID'leri yeniden kullanır: üst, çocuktan sonra oluşmuşsa artık başka süreçtir.
        TaskProc? Parent(TaskProc c) =>
            c.ParentPid != c.Pid && byPid.TryGetValue(c.ParentPid, out var parent) && parent.CreateTime <= c.CreateTime ? parent : null;

        // Uygulamalar: görünür penceresi olan süreçler; aynı çalıştırılabilir dosya tek satır (Görev Yöneticisi gibi).
        var appKeyByPid = new Dictionary<int, string>();
        var appDirs = new List<(string Dir, string Key)>();
        var apps = new Dictionary<string, TaskGroup>();
        foreach (var (pid, titles) in appWindows)
        {
            if (pid == myPid || !byPid.TryGetValue(pid, out var p)) continue;
            var key = "app:" + (p.Path ?? p.Image).ToLowerInvariant();
            appKeyByPid[pid] = key;
            if (!apps.TryGetValue(key, out var group))
            {
                apps[key] = group = new TaskGroup
                {
                    Id = key, Kind = TaskKind.App, Path = p.Path ?? "",
                    Name = p.Path is null ? System.IO.Path.GetFileNameWithoutExtension(p.Image) : displayName(p.Path),
                };
                // Uygulamanın kendi klasöründeki yardımcı süreçler (başka üstten başlasalar da) uygulamaya aittir.
                if (p.Path is not null && !IsSystem(p, mySession) && !IsInterpreter(p.Image) && System.IO.Path.GetDirectoryName(p.Path) is { Length: > 3 } dir)
                    appDirs.Add((dir.TrimEnd('\\') + "\\", key));
            }
            group.SearchText += " " + string.Join(' ', titles);
        }
        appDirs.Sort((a, b) => b.Dir.Length.CompareTo(a.Dir.Length));

        string? Owner(TaskProc p)
        {
            var cur = p;
            for (var depth = 0; cur is not null && depth < 40; depth++)
            {
                if (cur != p && (cur.Pid == myPid || IsShell(cur))) break;
                if (appKeyByPid.TryGetValue(cur.Pid, out var key)) return key;
                if (cur != p && Boundary(cur)) break;
                cur = Parent(cur);
            }
            if (p.Path is null || IsSystem(p, mySession) || IsInterpreter(p.Image)) return null;
            foreach (var (dir, key) in appDirs)
                if (p.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return key;
            return null;
        }

        // Süreç ağacı tek birimdir: bir betiğin/programın başlattığı çocuklar onun satırına eklenir.
        TaskProc Top(TaskProc p)
        {
            var cur = p;
            for (var depth = 0; depth < 40; depth++)
            {
                var parent = Parent(cur);
                if (parent is null || parent.Pid == myPid || Boundary(parent) || appKeyByPid.ContainsKey(parent.Pid)) break;
                cur = parent;
            }
            return cur;
        }

        var identities = new Dictionary<int, (string Key, string Name, string Detail, bool System)>();
        (string Key, string Name, string Detail, bool System) Identify(TaskProc top)
        {
            var system = IsSystem(top, mySession);
            string key, name, detail;
            if (top.Path is { } path)
            {
                key = path.ToLowerInvariant();
                name = displayName(path);
                detail = Tilde(System.IO.Path.GetDirectoryName(path) ?? "", home);
                if (!system && IsInterpreter(top.Image) && top.Session == mySession && top.CommandLine is { } command
                    && ScriptLabel(splitArgs(command)) is { Length: > 0 } label)
                {
                    key += "|" + label;
                    name = label;
                    detail = top.Image;
                }
            }
            else
            {
                key = top.Image.ToLowerInvariant();
                name = top.Image;
                detail = IsProtected(top) ? "Windows çekirdek süreci" : "Başka oturum ya da yönetici süreci";
            }
            return ((system ? "sys:" : "ins:") + key, name, detail, system);
        }

        var others = new Dictionary<string, TaskGroup>();
        foreach (var p in procs)
        {
            if (p.Pid == myPid || p.Pid <= 0) continue;
            var mem = p.PrivateBytes;
            var c = cpu.GetValueOrDefault(p.Pid);
            var g = gpu.GetValueOrDefault(p.Pid);
            var admin = p.Session != mySession || p.Path is null;
            TaskGroup group;
            if (Owner(p) is { } appKey && apps.TryGetValue(appKey, out var app)) group = app;
            else
            {
                var top = Top(p);
                if (!identities.TryGetValue(top.Pid, out var id)) identities[top.Pid] = id = Identify(top);
                if (!others.TryGetValue(id.Key, out var existing))
                {
                    others[id.Key] = existing = new TaskGroup
                    {
                        Id = id.Key, Name = id.Name, Detail = id.Detail, Kind = id.System ? TaskKind.System : TaskKind.Installed,
                        Path = top.Path ?? "", SearchText = top.Image,
                    };
                }
                group = existing;
                if (p == top && IsProtected(top)) group.Protected = true;
            }
            group.Pids.Add(p.Pid);
            group.Created[p.Pid] = p.CreateTime;
            group.MemBytes += mem;
            group.Cpu += c;
            group.Gpu = Math.Max(group.Gpu, g);
            if (admin) group.NeedsAdmin = true;
            if (p.Critical) group.Protected = true;
            if (!group.SearchText.Contains(p.Image, StringComparison.OrdinalIgnoreCase)) group.SearchText += " " + p.Image;
        }

        foreach (var app in apps.Values)
        {
            if (app.Pids.Count == 0) continue;
            app.Detail = app.Pids.Count > 1 ? $"{app.Pids.Count} süreç" : "1 süreç";
            app.SearchText = $"{app.Name} {app.Detail} {app.SearchText}";
            app.Cpu = Math.Min(100, app.Cpu);
            snap.Apps.Add(app);
        }
        foreach (var group in others.Values)
        {
            if (group.Pids.Count > 1) group.Detail = $"{group.Pids.Count} süreç · " + group.Detail;
            group.SearchText = $"{group.Name} {group.Detail} {group.SearchText}";
            group.Cpu = Math.Min(100, group.Cpu);
            (group.Kind == TaskKind.System ? snap.System : snap.Installed).Add(group);
        }
        return snap;
    }
}

/// <summary>Canlı örnekleyici: süreçler + CPU farkı + GPU + pencereler. Bir anda tek örnekleme (kilitli).</summary>
public sealed class TaskMonitor : IDisposable
{
    static TaskMonitor? shared;
    /// <summary>Görev Yöneticisi ve Başlangıç sayfası aynı örnekleyiciyi kullanır (Mac'te tek Store).</summary>
    public static TaskMonitor Shared => shared ??= new TaskMonitor();

    readonly object gate = new();
    public int MyPid { get; } = Environment.ProcessId;
    public int MySession { get; }
    readonly int cores = Math.Max(1, Environment.ProcessorCount);
    readonly string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    IntPtr buffer;
    int bufferSize = 1 << 20;
    Dictionary<(int, long), long> previousCpu = new();
    long previousStamp;
    (long Busy, long Total)? previousSystem;
    readonly Dictionary<(int, long), (string? Path, bool Critical, string? CommandLine)> inspected = new();
    readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ImageSource?> icons = new(StringComparer.OrdinalIgnoreCase);
    GpuSampler? gpu;
    bool gpuTried;

    public TaskSnapshot? Last { get; private set; }

    public TaskMonitor()
    {
        try { MySession = Process.GetCurrentProcess().SessionId; } catch { MySession = 1; }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            buffer = IntPtr.Zero;
            gpu?.Dispose();
            gpu = null;
        }
    }

    /// <summary>Bir örnek al (arka plan iş parçacığında çağrılmalı). İlk örnekte CPU 0 görünür; ikincisinden itibaren gerçek.</summary>
    public TaskSnapshot Sample(bool withGpu = true)
    {
        lock (gate)
        {
            if (IntPtr.Size != 8) throw new PlatformNotSupportedException("Görev Yöneticisi 64 bit Windows ister.");
            var raw = QueryProcesses();
            var stamp = Stopwatch.GetTimestamp();
            var elapsed = previousStamp == 0 ? 0 : (double)(stamp - previousStamp) / Stopwatch.Frequency * 10_000_000;
            previousStamp = stamp;

            var procs = new List<TaskProc>(raw.Count);
            var cpu = new Dictionary<int, double>();
            var nextCpu = new Dictionary<(int, long), long>(raw.Count);
            var seen = new HashSet<(int, long)>();
            foreach (var r in raw)
            {
                var key = (r.Pid, r.Create);
                seen.Add(key);
                if (!inspected.TryGetValue(key, out var info)) inspected[key] = info = Inspect(r.Pid, r.Image);
                procs.Add(new TaskProc(r.Pid, r.Parent, r.Create, r.CpuTime, r.Private, r.Session, r.Image, info.Path, info.Critical, info.CommandLine));
                nextCpu[key] = r.CpuTime;
                if (elapsed > 0 && previousCpu.TryGetValue(key, out var before))
                    cpu[r.Pid] = Math.Clamp((r.CpuTime - before) / (elapsed * cores) * 100, 0, 100);
            }
            previousCpu = nextCpu;
            foreach (var stale in inspected.Keys.Where(k => !seen.Contains(k)).ToList()) inspected.Remove(stale);

            double? gpuTotal = null;
            var gpuPerPid = new Dictionary<int, double>();
            if (withGpu)
            {
                if (!gpuTried) { gpuTried = true; gpu = GpuSampler.TryCreate(); }
                if (gpu?.Sample() is { } g) { gpuTotal = g.Total; gpuPerPid = g.PerPid; }
            }

            var byPid = raw.ToDictionary(r => r.Pid, r => r.Image);
            var windows = TaskWindows.AppWindows(byPid);
            var snap = TaskGrouper.Group(procs, windows, cpu, gpuPerPid, MyPid, MySession, DisplayName, TaskNative.SplitArgs, home);
            foreach (var group in snap.Apps.Concat(snap.Installed))
                if (group.Path.Length > 0) group.Icon = Icon(group.Path);
            snap.Stats = SystemStats(gpuTotal);
            Last = snap;
            return snap;
        }
    }

    readonly record struct Raw(int Pid, int Parent, long Create, long CpuTime, ulong Private, int Session, string Image);

    // SYSTEM_PROCESS_INFORMATION (x64) alan konumları.
    const int OffNext = 0x00, OffPrivateWs = 0x08, OffCreate = 0x20, OffUser = 0x28, OffKernel = 0x30, OffNameLength = 0x38,
        OffNameBuffer = 0x40, OffPid = 0x50, OffParent = 0x58, OffSession = 0x64;

    List<Raw> QueryProcesses()
    {
        while (true)
        {
            if (buffer == IntPtr.Zero) buffer = Marshal.AllocHGlobal(bufferSize);
            var status = TaskNative.NtQuerySystemInformation(5, buffer, bufferSize, out var needed);
            if (status == unchecked((int)0xC0000004))
            {
                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
                bufferSize = Math.Max(bufferSize * 2, needed + 65_536);
                continue;
            }
            if (status != 0) throw new Win32Exception($"süreç listesi okunamadı (0x{status:X8})");
            break;
        }
        var list = new List<Raw>(512);
        var offset = 0;
        while (true)
        {
            var entry = buffer + offset;
            var next = Marshal.ReadInt32(entry, OffNext);
            var pid = (int)Marshal.ReadInt64(entry, OffPid);
            if (pid != 0)   // 0 = Sistem Boşta İşlemi: süreç değil, boş CPU zamanı
            {
                var length = (ushort)Marshal.ReadInt16(entry, OffNameLength);
                var namePtr = Marshal.ReadIntPtr(entry, OffNameBuffer);
                var image = namePtr == IntPtr.Zero || length == 0 ? (pid == 4 ? "System" : "?") : Marshal.PtrToStringUni(namePtr, length / 2);
                list.Add(new Raw(pid, (int)Marshal.ReadInt64(entry, OffParent), Marshal.ReadInt64(entry, OffCreate),
                    Marshal.ReadInt64(entry, OffUser) + Marshal.ReadInt64(entry, OffKernel), (ulong)Marshal.ReadInt64(entry, OffPrivateWs),
                    Marshal.ReadInt32(entry, OffSession), image));
            }
            if (next <= 0) break;
            offset += next;
            if (offset >= bufferSize) break;
        }
        return list;
    }

    static bool criticalApiMissing;

    static (string? Path, bool Critical, string? CommandLine) Inspect(int pid, string image)
    {
        if (pid <= 4) return (null, true, null);
        var handle = TaskNative.OpenProcess(TaskNative.QueryLimited, false, pid);
        if (handle == IntPtr.Zero) return (null, false, null);
        try
        {
            string? path = null;
            var text = new StringBuilder(1024);
            var size = text.Capacity;
            if (TaskNative.QueryFullProcessImageName(handle, 0, text, ref size)) path = text.ToString(0, size);
            var critical = false;
            if (!criticalApiMissing)
            {
                try { if (TaskNative.IsProcessCritical(handle, out var c)) critical = c; }
                catch (EntryPointNotFoundException) { criticalApiMissing = true; }
            }
            var command = TaskGrouper.IsInterpreter(image) ? TaskNative.CommandLine(handle) : null;
            return (path, critical, command);
        }
        finally { TaskNative.CloseHandle(handle); }
    }

    string DisplayName(string path)
    {
        if (names.TryGetValue(path, out var name)) return name;
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            name = string.IsNullOrWhiteSpace(description) ? System.IO.Path.GetFileNameWithoutExtension(path) : description;
        }
        catch { name = System.IO.Path.GetFileNameWithoutExtension(path); }
        names[path] = name;
        return name;
    }

    ImageSource? Icon(string path)
    {
        if (icons.TryGetValue(path, out var icon)) return icon;
        icon = LoadIcon(path);
        icons[path] = icon;
        return icon;
    }

    /// <summary>Dosyanın simgesi; arka plan iş parçacığında kurulup dondurulur (arayüze güvenle geçer).</summary>
    public static ImageSource? LoadIcon(string path)
    {
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;
            using var bitmap = icon.ToBitmap();
            var rect = new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Bgra32, null, data.Scan0, data.Stride * bitmap.Height, data.Stride);
                source.Freeze();
                return source;
            }
            finally { bitmap.UnlockBits(data); }
        }
        catch { return null; }
    }

    TaskSystemStats SystemStats(double? gpuTotal)
    {
        var stats = new TaskSystemStats { Gpu = gpuTotal };
        var memory = new TaskNative.MemoryStatus { Length = (uint)Marshal.SizeOf<TaskNative.MemoryStatus>() };
        if (TaskNative.GlobalMemoryStatusEx(ref memory))
        {
            stats.MemTotal = memory.TotalPhys;
            stats.MemUsed = memory.TotalPhys > memory.AvailPhys ? memory.TotalPhys - memory.AvailPhys : 0;
        }
        if (TaskNative.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user;   // çekirdek süresi boşta süresini de içerir
            var busy = total - idle;
            if (previousSystem is { } before && total > before.Total)
                stats.Cpu = Math.Clamp((double)(busy - before.Busy) / (total - before.Total) * 100, 0, 100);
            previousSystem = (busy, total);
        }
        return stats;
    }
}

/// <summary>Görev çubuğundaki gibi uygulama pencereleri (görünür, sahipsiz, araç penceresi değil, gizlenmemiş).</summary>
public static class TaskWindows
{
    static readonly HashSet<string> SkipClasses = new(StringComparer.Ordinal) { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    public static bool IsAppWindow(IntPtr hwnd)
    {
        if (!TaskNative.IsWindowVisible(hwnd) || TaskNative.GetWindowTextLength(hwnd) == 0) return false;
        var ex = (long)TaskNative.GetWindowLongPtr(hwnd, TaskNative.GwlExStyle);
        if ((ex & TaskNative.WsExAppWindow) == 0)
        {
            if (TaskNative.GetWindow(hwnd, TaskNative.GwOwner) != IntPtr.Zero) return false;
            if ((ex & (TaskNative.WsExToolWindow | TaskNative.WsExNoActivate)) != 0) return false;
        }
        if (TaskNative.DwmGetWindowAttribute(hwnd, TaskNative.DwmCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        var name = new StringBuilder(64);
        TaskNative.GetClassName(hwnd, name, name.Capacity);
        if (SkipClasses.Contains(name.ToString())) return false;
        return TaskNative.GetWindowRect(hwnd, out var r) && r.Right > r.Left && r.Bottom > r.Top;
    }

    /// <summary>pid → pencere başlıkları. UWP uygulamalarında çerçeve süreci yerine asıl uygulamanın süreci alınır.</summary>
    public static Dictionary<int, List<string>> AppWindows(IReadOnlyDictionary<int, string> images)
    {
        var result = new Dictionary<int, List<string>>();
        var title = new StringBuilder(512);
        TaskNative.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (!IsAppWindow(hwnd)) return true;
            TaskNative.GetWindowThreadProcessId(hwnd, out var raw);
            var pid = (int)raw;
            if (images.TryGetValue(pid, out var image) && string.Equals(image, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                var inner = 0;
                TaskNative.EnumWindowsProc child = (c, _) =>
                {
                    TaskNative.GetWindowThreadProcessId(c, out var cp);
                    if ((int)cp != pid) { inner = (int)cp; return false; }
                    return true;
                };
                TaskNative.EnumChildWindows(hwnd, child, IntPtr.Zero);
                GC.KeepAlive(child);
                if (inner == 0) return true;
                pid = inner;
            }
            title.Clear();
            TaskNative.GetWindowText(hwnd, title, title.Capacity);
            if (!result.TryGetValue(pid, out var list)) result[pid] = list = [];
            list.Add(title.ToString());
            return true;
        };
        TaskNative.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return result;
    }

    /// <summary>Süreçlerin üst düzey pencereleri. appOnly: yalnız uygulama pencereleri; değilse gizliler de (tepsi uygulamaları).</summary>
    public static List<IntPtr> Of(IReadOnlyCollection<int> pids, bool appOnly)
    {
        var set = pids.ToHashSet();
        var found = new List<IntPtr>();
        TaskNative.EnumWindowsProc callback = (hwnd, _) =>
        {
            TaskNative.GetWindowThreadProcessId(hwnd, out var raw);
            if (set.Contains((int)raw) && (!appOnly || IsAppWindow(hwnd))) found.Add(hwnd);
            return true;
        };
        TaskNative.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found;
    }
}

public enum TaskOutcomeKind { Ok, NotFound, Refused, Failed, NeedsAdmin, Cancelled }

public sealed record TaskOutcome(TaskOutcomeKind Kind, string Message = "", IReadOnlyList<int>? Denied = null)
{
    public bool IsOk => Kind == TaskOutcomeKind.Ok;
    public static TaskOutcome Ok { get; } = new(TaskOutcomeKind.Ok);
}

/// <summary>Kapatma (Mac ProcessActions karşılığı). Gözcü'nün kendisine ve kritik Windows süreçlerine asla dokunmaz.</summary>
public static class TaskActions
{
    const uint WmClose = 0x0010;

    /// <summary>Nazik kapatma: pencerelere WM_CLOSE (Process.CloseMainWindow'un yaptığı). Gönderilen pencere sayısı.</summary>
    public static int PostClose(TaskGroup group, bool appWindowsOnly)
    {
        if (group.Protected) return 0;
        var pids = SafePids(group);
        if (pids.Count == 0) return 0;
        var windows = TaskWindows.Of(pids, appWindowsOnly);
        foreach (var hwnd in windows) TaskNative.PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
        return windows.Count;
    }

    static List<int> SafePids(TaskGroup group) => group.Pids.Where(p => p > 4 && p != Environment.ProcessId).ToList();

    /// <summary>Zorla kapatma (TerminateProcess). Yetki yetmeyenler Denied'da döner (yönetici izniyle kapatılabilir).</summary>
    public static TaskOutcome Terminate(TaskGroup group)
    {
        if (group.Protected) return new(TaskOutcomeKind.Refused, $"{group.Name} Windows'un çekirdek sürecidir; kapatılması oturumu düşürür.");
        var targets = SafePids(group);
        if (targets.Count == 0) return new(TaskOutcomeKind.Refused, "Bu süreç kapatılamaz.");
        var killed = 0;
        var denied = new List<int>();
        var lastError = 0;
        foreach (var pid in targets)
        {
            var handle = TaskNative.OpenProcess(TaskNative.Terminate | TaskNative.QueryLimited, false, pid);
            if (handle == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == 5) denied.Add(pid);
                else if (error != 87) lastError = error;   // 87: süreç artık yok
                continue;
            }
            try
            {
                if (!SameProcess(handle, group, pid)) continue;   // PID başka sürece geçmiş: dokunma
                if (IsCritical(handle)) continue;
                if (TaskNative.TerminateProcess(handle, 1)) killed++;
                else
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == 5) denied.Add(pid); else lastError = error;
                }
            }
            finally { TaskNative.CloseHandle(handle); }
        }
        if (denied.Count > 0) return new(TaskOutcomeKind.NeedsAdmin, $"{group.Name} yönetici olarak çalışıyor.", denied);
        if (killed > 0) return TaskOutcome.Ok;
        if (lastError != 0) return new(TaskOutcomeKind.Failed, new Win32Exception(lastError).Message);
        return new(TaskOutcomeKind.NotFound);
    }

    static bool SameProcess(IntPtr handle, TaskGroup group, int pid) =>
        !group.Created.TryGetValue(pid, out var created) || created == 0
        || !TaskNative.GetProcessTimes(handle, out var creation, out _, out _, out _) || creation == created;

    static bool IsCritical(IntPtr handle)
    {
        try { return TaskNative.IsProcessCritical(handle, out var critical) && critical; }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// <summary>Yönetici izniyle zorla kapatma (Windows izin penceresi açılır; kullanıcı vazgeçebilir).</summary>
    public static async Task<TaskOutcome> TerminateElevated(TaskGroup group, IReadOnlyList<int> pids)
    {
        if (group.Protected) return new(TaskOutcomeKind.Refused, $"{group.Name} kapatılamaz.");
        var targets = pids.Where(p => p > 4 && p != Environment.ProcessId).ToList();
        // Kapatmadan önce: PID hâlâ aynı süreç mi (okuma yetkisi çoğunlukla vardır)?
        targets = targets.Where(pid =>
        {
            var handle = TaskNative.OpenProcess(TaskNative.QueryLimited, false, pid);
            if (handle == IntPtr.Zero) return true;
            try { return SameProcess(handle, group, pid) && !IsCritical(handle); }
            finally { TaskNative.CloseHandle(handle); }
        }).ToList();
        if (targets.Count == 0) return new(TaskOutcomeKind.NotFound);
        try
        {
            var info = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                "/F " + string.Join(' ', targets.Select(p => $"/PID {p}")))
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            using var process = Process.Start(info);
            if (process is null) return new(TaskOutcomeKind.Failed, "taskkill başlatılamadı");
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? TaskOutcome.Ok : new(TaskOutcomeKind.Failed, $"taskkill çıkış kodu {process.ExitCode}");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return new(TaskOutcomeKind.Cancelled); }
        catch (Exception e) { return new(TaskOutcomeKind.Failed, e.Message); }
    }

    public static bool IsAlive(int pid, long created)
    {
        var handle = TaskNative.OpenProcess(TaskNative.QueryLimited | TaskNative.Synchronize, false, pid);
        if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5;
        try
        {
            if (TaskNative.WaitForSingleObject(handle, 0) == 0) return false;   // sinyalli = bitmiş
            return created == 0 || !TaskNative.GetProcessTimes(handle, out var creation, out _, out _, out _) || creation == created;
        }
        finally { TaskNative.CloseHandle(handle); }
    }
}

/// <summary>Başlangıç öğesi: Run anahtarı değeri ya da Başlangıç klasöründeki dosya.</summary>
public sealed class StartupItem
{
    public required string Id { get; init; }
    public required string Section { get; init; }
    public required string Title { get; init; }
    public string Command { get; init; } = "";
    public string? Target { get; init; }
    /// <summary>Başlangıç klasöründeki dosya (kayıt öğesinde null).</summary>
    public string? FilePath { get; init; }
    public bool Machine { get; init; }
    public bool Enabled { get; init; }
    /// <summary>Windows'un aç/kapa kaydı (Görev Yöneticisi ve Ayarlar > Başlangıç uygulamaları da bunu kullanır).</summary>
    public required string ApprovalKey { get; init; }
    public required string ApprovalName { get; init; }
    public string Source { get; init; } = "";
}

/// <summary>
/// Başlangıç öğeleri (HKCU/HKLM Run, Başlangıç klasörleri). Devre dışı bırakma Windows'un kendi yöntemiyle yapılır
/// (StartupApproved kaydı): komut silinmez, "Etkinleştir" birebir geri alır. Mac'teki DNS/LaunchAgent taramasının karşılığı.
/// </summary>
public static class StartupItems
{
    public const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static List<StartupItem> Scan()
    {
        var list = new List<StartupItem>();
        ReadRun(list, RegistryHive.CurrentUser, RegistryView.Default, "hkcu", "Bu kullanıcı", ApprovedRoot + "Run", machine: false);
        ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry64, "hklm", "Tüm kullanıcılar", ApprovedRoot + "Run", machine: true);
        ReadRun(list, RegistryHive.LocalMachine, RegistryView.Registry32, "hklm32", "Tüm kullanıcılar", ApprovedRoot + "Run32", machine: true);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "klasor", machine: false);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "klasor-ortak", machine: true);
        return list;
    }

    static RegistryKey OpenRoot(RegistryHive hive, RegistryView view) => RegistryKey.OpenBaseKey(hive, view);

    static RegistryKey ApprovalRoot(bool machine) =>
        OpenRoot(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, machine ? RegistryView.Registry64 : RegistryView.Default);

    static bool IsEnabled(bool machine, string approvalKey, string name)
    {
        try
        {
            using var root = ApprovalRoot(machine);
            using var key = root.OpenSubKey(approvalKey);
            return key?.GetValue(name) is not byte[] { Length: > 0 } bytes || (bytes[0] & 1) == 0;
        }
        catch { return true; }
    }

    static void ReadRun(List<StartupItem> list, RegistryHive hive, RegistryView view, string source, string section, string approvalKey, bool machine)
    {
        try
        {
            using var root = OpenRoot(hive, view);
            using var key = root.OpenSubKey(RunKey);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                if (name.Length == 0 || key.GetValue(name) is not string command) continue;
                list.Add(new StartupItem
                {
                    Id = source + "|" + name, Section = section, Title = name, Command = command, Target = TargetOf(command),
                    Machine = machine, Enabled = IsEnabled(machine, approvalKey, name), ApprovalKey = approvalKey, ApprovalName = name, Source = source,
                });
            }
        }
        catch (Exception e) { Log.Write($"başlangıç öğeleri ({source}): {e.GetType().Name}"); }
    }

    static void ReadFolder(List<StartupItem> list, string folder, string source, bool machine)
    {
        try
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var fileName = System.IO.Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var (target, arguments) = fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLink.Resolve(file) : (file, "");
                list.Add(new StartupItem
                {
                    Id = source + "|" + fileName, Section = "Başlangıç klasörü", Title = System.IO.Path.GetFileNameWithoutExtension(fileName),
                    Command = target is null ? file : (target + (arguments.Length > 0 ? " " + arguments : "")), Target = target, FilePath = file,
                    Machine = machine, Enabled = IsEnabled(machine, ApprovedRoot + "StartupFolder", fileName),
                    ApprovalKey = ApprovedRoot + "StartupFolder", ApprovalName = fileName, Source = source,
                });
            }
        }
        catch (Exception e) { Log.Write($"başlangıç klasörü ({source}): {e.GetType().Name}"); }
    }

    /// <summary>Komut satırındaki çalıştırılabilir dosya (tırnaklı ya da ".exe"ye kadar).</summary>
    public static string? TargetOf(string command)
    {
        var text = Environment.ExpandEnvironmentVariables(command.Trim());
        string? exe;
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            exe = end > 1 ? text[1..end] : null;
        }
        else
        {
            var i = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            exe = i > 0 ? text[..(i + 4)] : text.Split(' ', 2)[0];
        }
        if (string.IsNullOrWhiteSpace(exe)) return null;
        try
        {
            if (System.IO.Path.IsPathRooted(exe)) return System.IO.Path.GetFullPath(exe);
            var inSystem = System.IO.Path.Combine(Environment.SystemDirectory, exe);
            return File.Exists(inSystem) ? inSystem : exe;
        }
        catch { return null; }
    }

    /// <summary>Windows'un biçimi: ilk bayt çift = etkin (02), tek = devre dışı (03) + 8 bayt kapatılma zamanı.</summary>
    public static byte[] ApprovalBytes(bool enabled)
    {
        var bytes = new byte[12];
        bytes[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(bytes, 4);
        return bytes;
    }

    /// <summary>Etkinleştir / devre dışı bırak. Tüm kullanıcılar öğesinde yetki yetmezse ve izin varsa Windows yönetici izni istenir.</summary>
    public static async Task<TaskOutcome> SetEnabled(StartupItem item, bool enabled, bool allowElevation)
    {
        var data = ApprovalBytes(enabled);
        try
        {
            await Task.Run(() =>
            {
                using var root = ApprovalRoot(item.Machine);
                using var key = root.CreateSubKey(item.ApprovalKey, writable: true);
                key.SetValue(item.ApprovalName, data, RegistryValueKind.Binary);
            });
            return TaskOutcome.Ok;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (!item.Machine || !allowElevation) return new(TaskOutcomeKind.NeedsAdmin, "Bu öğe tüm kullanıcılar için; değiştirmek yönetici izni ister.");
            if (item.ApprovalName.Contains('"')) return new(TaskOutcomeKind.Failed, "Öğe adında tırnak var; yönetici yoluyla değiştirilemez.");
            try
            {
                var hex = Convert.ToHexString(data);
                var info = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "reg.exe"),
                    $"add \"HKLM\\{item.ApprovalKey}\" /v \"{item.ApprovalName}\" /t REG_BINARY /d {hex} /f /reg:64")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                using var process = Process.Start(info);
                if (process is null) return new(TaskOutcomeKind.Failed, "reg başlatılamadı");
                await process.WaitForExitAsync();
                return process.ExitCode == 0 ? TaskOutcome.Ok : new(TaskOutcomeKind.Failed, $"reg çıkış kodu {process.ExitCode}");
            }
            catch (Win32Exception w) when (w.NativeErrorCode == 1223) { return new(TaskOutcomeKind.Cancelled); }
            catch (Exception w) { return new(TaskOutcomeKind.Failed, w.Message); }
        }
        catch (Exception e) { return new(TaskOutcomeKind.Failed, e.Message); }
    }
}

/// <summary>.lnk kısayolunun hedefi (IShellLink).</summary>
static class ShellLink
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    sealed class CShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
    }

    public static (string? Target, string Arguments) Resolve(string path)
    {
        object? link = null;
        try
        {
            link = new CShellLink();
            ((IPersistFile)link).Load(path, 0);
            var shell = (IShellLinkW)link;
            var target = new StringBuilder(1024);
            shell.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            var arguments = new StringBuilder(2048);
            shell.GetArguments(arguments, arguments.Capacity);
            return (target.Length > 0 ? target.ToString() : null, arguments.ToString());
        }
        catch { return (null, ""); }
        finally { if (link is not null) Marshal.FinalReleaseComObject(link); }
    }
}

/// <summary>Ekran kartı kullanımı (performans sayaçları: "GPU Engine"). Sayaç yoksa (sürücüsüz makine) null döner.</summary>
sealed class GpuSampler : IDisposable
{
    IntPtr query, counter;
    const uint FormatDouble = 0x00000200, FormatNoCap = 0x00008000, MoreData = 0x800007D2;

    public static GpuSampler? TryCreate()
    {
        try
        {
            var sampler = new GpuSampler();
            if (TaskNative.PdhOpenQuery(null, IntPtr.Zero, out sampler.query) != 0) return null;
            if (TaskNative.PdhAddEnglishCounter(sampler.query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out sampler.counter) != 0)
            {
                sampler.Dispose();
                return null;
            }
            TaskNative.PdhCollectQueryData(sampler.query);
            return sampler;
        }
        catch { return null; }
    }

    public (double? Total, Dictionary<int, double> PerPid)? Sample()
    {
        var perPid = new Dictionary<int, double>();
        try
        {
            if (TaskNative.PdhCollectQueryData(query) != 0) return null;
            uint size = 0;
            var status = TaskNative.PdhGetFormattedCounterArray(counter, FormatDouble | FormatNoCap, ref size, out var count, IntPtr.Zero);
            if (status != MoreData || size == 0) return (0, perPid);   // örnek yok: ekran kartı boşta
            var memory = Marshal.AllocHGlobal((int)size);
            try
            {
                if (TaskNative.PdhGetFormattedCounterArray(counter, FormatDouble | FormatNoCap, ref size, out count, memory) != 0) return (0, perPid);
                var engines = new Dictionary<string, double>();
                for (var i = 0; i < count; i++)
                {
                    // PDH_FMT_COUNTERVALUE_ITEM_W (x64): ad işaretçisi 0, durum 8, değer 16; öğe 24 bayt.
                    var item = memory + i * 24;
                    var namePtr = Marshal.ReadIntPtr(item, 0);
                    var itemStatus = Marshal.ReadInt32(item, 8);
                    var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                    if (itemStatus is not (0 or 1) || namePtr == IntPtr.Zero || double.IsNaN(value) || value <= 0) continue;
                    var name = Marshal.PtrToStringUni(namePtr) ?? "";
                    // pid_1234_luid_0x…_phys_0_eng_3_engtype_3D
                    if (!name.StartsWith("pid_", StringComparison.Ordinal)) continue;
                    var underscore = name.IndexOf('_', 4);
                    if (underscore < 0 || !int.TryParse(name.AsSpan(4, underscore - 4), out var pid)) continue;
                    var engine = name[(underscore + 1)..];
                    engines[engine] = engines.GetValueOrDefault(engine) + value;
                    perPid[pid] = Math.Max(perPid.GetValueOrDefault(pid), Math.Min(100, value));
                }
                return (engines.Count == 0 ? 0 : Math.Min(100, engines.Values.Max()), perPid);
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        catch { return null; }
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) TaskNative.PdhCloseQuery(query);
        query = IntPtr.Zero;
    }
}

/// <summary>Görev Yöneticisi tercihleri (kendi dosyası: AppPaths.Root\gorev-yoneticisi.json).</summary>
public sealed class TasksSettings
{
    public int Tab { get; set; }
    public int Sort { get; set; }
    public bool ShowSystemProcs { get; set; }
    /// <summary>İlk taramada var olan başlangıç öğeleri "bilinen" sayılır; sonradan eklenenler YENİ işaretlenir.</summary>
    public bool StartupBaselined { get; set; }
    public List<string> KnownStartup { get; set; } = [];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static string FilePath => System.IO.Path.Combine(AppPaths.Root, "gorev-yoneticisi.json");

    public static TasksSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<TasksSettings>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (Exception e) { Log.Write("görev yöneticisi ayarları okunamadı: " + e.GetType().Name); }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) { Log.Write("görev yöneticisi ayarları yazılamadı: " + e.GetType().Name); }
    }
}

static class TaskNative
{
    public const uint QueryLimited = 0x1000, Terminate = 0x0001, Synchronize = 0x00100000;
    public const int GwlExStyle = -20, DwmCloaked = 14;
    public const uint GwOwner = 4;
    public const long WsExToolWindow = 0x80, WsExAppWindow = 0x40000, WsExNoActivate = 0x08000000;

    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("ntdll.dll")] public static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returnLength);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr buffer, int length, out int returnLength);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "QueryFullProcessImageNameW")]
    public static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool IsProcessCritical(IntPtr process, out bool critical);
    [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextLengthW")] public static extern int GetWindowTextLength(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] public static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")] public static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    public static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
    [DllImport("pdh.dll")] public static extern uint PdhCloseQuery(IntPtr query);

    /// <summary>Sürecin komut satırı (ProcessCommandLineInformation; yalnız sınırlı okuma yetkisi ister).</summary>
    public static string? CommandLine(IntPtr process)
    {
        var size = 4096;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var memory = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQueryInformationProcess(process, 60, memory, size, out var needed);
                if (status == unchecked((int)0xC0000004) || status == unchecked((int)0x80000005)) { size = Math.Max(size * 2, needed + 16); continue; }
                if (status != 0) return null;
                var length = (ushort)Marshal.ReadInt16(memory, 0);
                var text = Marshal.ReadIntPtr(memory, 8);
                return text == IntPtr.Zero || length == 0 ? null : Marshal.PtrToStringUni(text, length / 2);
            }
            finally { Marshal.FreeHGlobal(memory); }
        }
        return null;
    }

    public static IReadOnlyList<string> SplitArgs(string commandLine)
    {
        var argv = CommandLineToArgvW(commandLine, out var count);
        if (argv == IntPtr.Zero) return [];
        try
        {
            var list = new List<string>(count);
            for (var i = 0; i < count; i++) list.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "");
            return list;
        }
        finally { LocalFree(argv); }
    }
}
