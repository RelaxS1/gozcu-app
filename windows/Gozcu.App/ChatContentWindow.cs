using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Gozcu.App;

/// <summary>
/// WhatsApp masaüstü (WhatsApp.Root, WinUI 3 + WebView2): web sayfası uygulama penceresinin UIA ağacında YOK — WebView2
/// kutusu boş bir "Pane" görünür (UIA2 de UIA3 de). Sayfa, WebView2'nin kendi sürecindeki (msedgewebview2) üst düzey
/// pencerede durur: "Chrome_WidgetWin_1", uygulama penceresinin içiyle aynı yer ve boyutta. Okuyucular UIA kökü olarak o
/// pencereyi kullanır (Windows CI'da gerçek WhatsApp masaüstüyle ölçüldü, 9 Ara 2026; EFE dökümü aynı yapıyı gösterdi).
/// Pencere yalnız sahibi uygulama penceresiyse ya da süreci uygulamanın alt süreciyse kabul edilir (başka uygulamanın
/// WebView2'si karışmasın).
/// </summary>
public static class ChatContentWindow
{
    const string HostClass = "WinUIDesktopWin32WindowClass";
    static readonly object gate = new();
    static (IntPtr Host, IntPtr Content, string How, long At) last;

    /// <summary>Son eşleşen (uygulama penceresi → içerik penceresi): sinyal kancası içerik penceresinin olaylarını da alsın.</summary>
    public static IntPtr LastContent => last.Content;
    public static IntPtr LastHost => last.Host;

    /// <summary>UIA okumasında kök olacak pencere: WebView2 barındıran WinUI penceresinde içerik penceresi, değilse kendisi.</summary>
    public static IntPtr For(IntPtr host, out string how)
    {
        how = "";
        if (host == IntPtr.Zero || ClassOf(host) != HostClass) return host;
        lock (gate)
        {
            if (last.Host == host && Stopwatch.GetElapsedTime(last.At) < TimeSpan.FromSeconds(4)
                && (last.Content == IntPtr.Zero || Native.IsWindow(last.Content) && IsWindowVisible(last.Content)))
            {
                how = last.How;
                return last.Content == IntPtr.Zero ? host : last.Content;
            }
        }
        var content = Find(host, out how);
        lock (gate) last = (host, content, how, Stopwatch.GetTimestamp());
        return content == IntPtr.Zero ? host : content;
    }

    public static IntPtr For(IntPtr host) => For(host, out _);

    static IntPtr Find(IntPtr host, out string how)
    {
        Native.GetWindowThreadProcessId(host, out var hostPid);
        if (!Native.GetWindowRect(host, out var h)) { how = "WebView2 penceresi aranamadı"; return IntPtr.Zero; }
        var parents = ProcessParents();
        IntPtr best = IntPtr.Zero;
        long bestArea = 0;
        var bestHow = "";
        var seen = 0;
        EnumWindows((w, _) =>
        {
            if (!IsWindowVisible(w) || ClassOf(w) != "Chrome_WidgetWin_1") return true;
            Native.GetWindowThreadProcessId(w, out var pid);
            if (!parents.TryGetValue(pid, out var info) || !info.Exe.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) return true;
            seen++;
            if (!Native.GetWindowRect(w, out var r)) return true;
            long width = r.Right - r.Left, height = r.Bottom - r.Top;
            if (width < 200 || height < 200) return true;
            // Uygulama penceresinin içinde (kenarlarda birkaç piksel pay).
            if (r.Left < h.Left - 8 || r.Top < h.Top - 8 || r.Right > h.Right + 8 || r.Bottom > h.Bottom + 8) return true;
            var owned = GetWindow(w, 4 /* GW_OWNER */) == host;
            var child = DescendsFrom(pid, hostPid, parents);
            if (!owned && !child) return true;
            if (width * height > bestArea)
            {
                bestArea = width * height;
                best = w;
                bestHow = $"WebView2 penceresi ({(owned ? "sahibi uygulama" : "uygulamanın alt süreci")})";
            }
            return true;
        }, IntPtr.Zero);
        how = best != IntPtr.Zero ? bestHow : $"WebView2 penceresi bulunamadı ({seen} aday)";
        return best;
    }

    static bool DescendsFrom(uint pid, uint ancestor, Dictionary<uint, (uint Parent, string Exe)> parents)
    {
        for (var i = 0; i < 4 && parents.TryGetValue(pid, out var info); i++)
        {
            if (info.Parent == ancestor) return true;
            if (info.Parent == 0 || info.Parent == pid) return false;
            pid = info.Parent;
        }
        return false;
    }

    static Dictionary<uint, (uint Parent, string Exe)> ProcessParents()
    {
        var map = new Dictionary<uint, (uint, string)>();
        var snapshot = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return map;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snapshot, ref entry)) return map;
            do map[entry.th32ProcessID] = (entry.th32ParentProcessID, entry.szExeFile);
            while (Process32NextW(snapshot, ref entry));
        }
        finally { CloseHandle(snapshot); }
        return map;
    }

    static string ClassOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
}
