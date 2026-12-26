using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gozcu.Core;
using Microsoft.Win32;

namespace Gozcu.App;

/// <summary>Gözcü'nün dosyaları: %APPDATA%\Gozcu (ayarlar, hazır yanıtlar, şifreli oturum), günlük %LOCALAPPDATA%\Gozcu.</summary>
public static class AppPaths
{
    /// <summary>Sınama, kullanıcının gerçek ayarlarına dokunmasın diye kökü değiştirebilir (GOZCU_VERI).</summary>
    public static string Root { get; set; } = System.Environment.GetEnvironmentVariable("GOZCU_VERI")
        ?? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Gozcu");
    public static string Settings => Path.Combine(Root, "ayarlar.json");
    public static string Replies => Path.Combine(Root, "HazirYanitlar.json");
    public static string Session => Path.Combine(Root, "oturum.dat");
    public static string Unfilled => Path.Combine(Root, "doldurulmadi.json");
    public static string Log => Path.Combine(Root, "gozcu.log");
    public static string? VoiceFolderOverride { get; set; }
    public static string VoiceFolder => VoiceFolderOverride
        ?? Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyMusic), "Gözcü Ses");
}

/// <summary>Kısa tanı günlüğü. Numara yazılmaz (yalnız son 4 rakam), mesaj/ses metni hiç yazılmaz.</summary>
public static class Log
{
    static readonly object Gate = new();

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Root);
                var info = new FileInfo(AppPaths.Log);
                if (info.Exists && info.Length > 512_000) File.Move(AppPaths.Log, AppPaths.Log + ".1", overwrite: true);
                File.AppendAllText(AppPaths.Log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{System.Environment.NewLine}");
            }
        }
        catch { /* günlük yazılamazsa uygulama durmasın */ }
        // Hata raporlayıcının kara kutusu ve hata satırı tanıması (kapalıysa hemen döner).
        try { Raporlayici.Gozle(line); } catch { }
    }
}

public sealed class AppSettings
{
    public string Environment { get; set; } = "live";
    public string? ProjectId { get; set; }
    public bool ShowCustomerCard { get; set; } = true;
    /// <summary>Sohbet listesinde Müşteri / Yeni / Boş yapıyor işaretleri (Mac ile aynı; varsayılan açık).</summary>
    public bool ShowListBadges { get; set; } = true;
    public bool CollectHints { get; set; } = true;
    /// <summary>Telegram uygulamasında kullanıcı adı yalnız "Bilgi" sütununda yazar: kapalıysa Gözcü bir kez açar.</summary>
    public bool TelegramInfo { get; set; } = true;
    public bool TelegramInfoOpened { get; set; }
    /// <summary>Ferdium'daki Telegram'dan bildirim gelmesi için düzeltme (<see cref="FerdiumTelegramFix"/>).</summary>
    public bool FerdiumTelegram { get; set; } = true;
    public bool LiveRefresh { get; set; } = true;
    public bool EndOfDay { get; set; } = true;
    public int EndOfDayMinutes { get; set; } = 23 * 60 + 30;
    /// <summary>Sohbet penceresi anahtarı ("whatsapp|" ya da "ferdium|Mia") → Payda hesabı.</summary>
    public Dictionary<string, string> AccountMap { get; set; } = new();
    /// <summary>Rehberde kayıtlı kişi (başlıkta ad) → kullanıcının bir kez yazdığı numara.</summary>
    public Dictionary<string, string> NameToPhone { get; set; } = new();
    public Dictionary<string, string> LastTone { get; set; } = new();
    public Dictionary<string, string> VoiceOverrides { get; set; } = new();
    // Eski sürümlerdeki kendi satış listesi (SaleOrder) kaldırıldı: seçenekler yalnız Payda'dan gelir (sahip 2026-12-07).
    // Eski ayar dosyalarındaki alan okunurken yok sayılır.
    /// <summary>Müşteri kartının yeri (sürükleyip bırakınca kaydedilir; yoksa sağ üst köşe).</summary>
    public CardPlacement? CardPlacement { get; set; }
    public bool FirstRunDone { get; set; }
    /// <summary>Hata raporlarını (numara/mesaj olmadan) geliştiriciye otomatik gönder (raporlar/PROTOKOL.md).</summary>
    public bool SendReports { get; set; } = true;
    /// <summary>Bildirimi gösterilmiş hatırlatmalar (her biri bir kez).</summary>
    public List<string> NotifiedReminders { get; set; } = [];
    /// <summary>Balonu gösterilmiş yeni sürüm (her sürüm bir kez uyarılır).</summary>
    public string? NotifiedUpdate { get; set; }
    /// <summary>Son çalışan sürüm: güncellemeden sonra "güncellendi" balonu için.</summary>
    public string? LastRunVersion { get; set; }
    /// <summary>Kendiliğinden kurulumu denenen son sürüm, kaç kez ve ne zaman (kurulamayan pakette döngü olmasın).</summary>
    public string? UpdateAttemptVersion { get; set; }
    public int UpdateAttempts { get; set; }
    public DateTimeOffset UpdateAttemptAt { get; set; }
    /// <summary>Güncelleme sırasında ana pencere açıktı: yeni sürüm de açık başlasın.</summary>
    public bool OpenAfterUpdate { get; set; }

    /// <summary>Kendiliğinden kurulum denemesini sayar ve kaydeder. false: bu sürüm yeterince denendi, düğmeyle kurulur.</summary>
    public bool BeginUpdateAttempt(string version, bool openAfter)
    {
        var now = DateTimeOffset.Now;
        if (!AutoUpdate.AttemptAllowed(version, UpdateAttemptVersion, UpdateAttempts, UpdateAttemptAt, now)) return false;
        UpdateAttempts = version == UpdateAttemptVersion && UpdateAttempts < AutoUpdate.MaxAttempts ? UpdateAttempts + 1 : 1;
        UpdateAttemptVersion = version;
        UpdateAttemptAt = now;
        OpenAfterUpdate = openAfter;
        Save();
        return true;
    }
    /// <summary>Noktalama düzeltici: açık mı, kısayol ("Ctrl+Alt+N").</summary>
    public bool SentenceFixEnabled { get; set; } = true;
    public string SentenceFixShortcut { get; set; } = Shortcut.Default.ToString();

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    [System.Text.Json.Serialization.JsonIgnore]
    public PaydaEnvironment PaydaEnvironment => Environment == "emulator" ? PaydaEnvironment.Emulator : PaydaEnvironment.Live;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings), Json) ?? new AppSettings();
                settings.DropBadNames();
                return settings;
            }
        }
        catch (Exception e) { Log.Write("ayarlar okunamadı: " + e.GetType().Name); }
        return new AppSettings();
    }

    /// <summary>
    /// Güvenilmez ad kayıtları silinir:
    /// - gün ayırıcısı ("Bugün", "Pazar") ya da WhatsApp düğmesi ("Engelle") — 3.4.1 öncesi okuyucu bunları kişi adı sanıyordu;
    /// - 3.4.1 öncesi hesapsız Ferdium kayıtları ("Ferdium|ad") — o sürümler dar sayfada başlık DÜĞMESİNİN yazısını da ad
    ///   okuyordu; kullanıcı o "ada" numara kaydedince numara her sohbete yapıştı (EFE: …27). Yeni kayıtlar hesaba bağlıdır.
    /// </summary>
    internal static List<string> BadNameKeys(IReadOnlyDictionary<string, string> map) =>
        map.Keys.Where(k => ChatHeader.NotAName(k[(k.LastIndexOf('|') + 1)..])
            || k.Split('|') is { Length: 2 } parts && parts[0].Equals("ferdium", StringComparison.OrdinalIgnoreCase)).ToList();

    internal int DropBadNames()
    {
        var bad = BadNameKeys(NameToPhone);
        foreach (var key in bad) NameToPhone.Remove(key);
        if (bad.Count > 0)
        {
            Log.Write($"ad hafızası: {bad.Count} güvenilmez kayıt silindi (gün/düğme yazısı ya da 3.4.1 öncesi Ferdium kaydı)");
            Save();
        }
        return bad.Count;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            var temp = AppPaths.Settings + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, AppPaths.Settings, overwrite: true);
        }
        catch (Exception e) { Log.Write("ayarlar yazılamadı: " + e.GetType().Name); }
    }
}

/// <summary>Payda oturumu Windows DPAPI ile (yalnız bu kullanıcı açabilir) şifreli dosyada durur.</summary>
public sealed class DpapiSessionStore : ISessionStore
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Gozcu.Payda.v1");

    Dictionary<string, string> ReadAll()
    {
        try
        {
            if (!File.Exists(AppPaths.Session)) return new();
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.Session), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? new();
        }
        catch { return new(); }
    }

    void WriteAll(Dictionary<string, string> items)
    {
        Directory.CreateDirectory(AppPaths.Root);
        var cipher = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(items), Entropy, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AppPaths.Session, cipher);
    }

    public string? Load(string key) => ReadAll().GetValueOrDefault(key);

    public void Save(string key, string value)
    {
        var items = ReadAll();
        items[key] = value;
        WriteAll(items);
    }

    public void Delete(string key)
    {
        var items = ReadAll();
        if (items.Remove(key)) WriteAll(items);
    }
}

/// <summary>Oturum açılınca başlatma: HKCU\…\Run (kurulum da aynı değeri yazar).</summary>
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string ValueName { get; set; } = "Gözcü";

    static string Command => $"\"{System.Environment.ProcessPath}\" --tray";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string value && value.Length > 0;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else if (key.GetValue(ValueName) is not null) key.DeleteValue(ValueName);
    }

    public static string? CurrentValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) as string;
    }
}

/// <summary>Win32 çağrıları.</summary>
public static class Native
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_LAYERED = 0x00080000;
    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104;
    public const int VK_BACK = 0x08, VK_TAB = 0x09, VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12,
        VK_CAPITAL = 0x14, VK_ESCAPE = 0x1B, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5,
        VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_PACKET = 0xE7, VK_V = 0x56, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
    public const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;
    /// <summary>Gözcü'nün kendi ürettiği tuş olayları bu imzayla işaretlenir (kanca kendi olayını saymaz).</summary>
    public static readonly IntPtr GozcuMark = new(0x47435A55);

    public delegate IntPtr LowLevelProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct LASTINPUTINFO { public uint cbSize, dwTime; }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [StructLayout(LayoutKind.Sequential)] public readonly record struct POINT(int X, int Y);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);
    public delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_SCROLLINGEND = 0x0013,
        EVENT_OBJECT_FOCUS = 0x8005, EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_NAMECHANGE = 0x800C,
        WINEVENT_OUTOFCONTEXT = 0x0000, WINEVENT_SKIPOWNPROCESS = 0x0002;
    public const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelProc proc, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int ToUnicodeEx(uint vk, uint scanCode, byte[] keyState, StringBuilder buffer, int bufferSize, uint flags, IntPtr layout);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    public static string WindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static uint ProcessId(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    /// <summary>Kartın ses bölümüne yazı yazılırken odak alabilmesi için WS_EX_NOACTIVATE geçici kaldırılır.</summary>
    public static void SetNoActivate(IntPtr hwnd, bool on)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = on ? ex | WS_EX_NOACTIVATE : ex & ~(long)WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    public static void MakeNoActivate(IntPtr hwnd)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
    }
    /// <summary>Tıklamayı alttaki pencereye geçiren, odak almayan, görev çubuğunda görünmeyen katman (liste işaretleri).</summary>
    public static void MakeClickThrough(IntPtr hwnd)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED));
    }

    /// <summary>Son kullanıcı girdisinin (klavye/fare) sistem saati; değişirse kullanıcı bir şeye dokunmuştur.</summary>
    public static uint LastInputTick()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : 0;
    }

    public static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)System.Environment.TickCount - info.dwTime)) : TimeSpan.Zero;
    }

    static INPUT Key(ushort vk, bool up, ushort scan = 0, bool unicode = false) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk, wScan = scan,
                dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (unicode ? KEYEVENTF_UNICODE : 0),
                dwExtraInfo = GozcuMark,
            },
        },
    };

    public static void Tap(ushort vk) => SendInput(2, [Key(vk, false), Key(vk, true)], Marshal.SizeOf<INPUT>());

    /// <summary>Değiştirici + tuş (Gözcü işaretli): Ctrl+C gibi.</summary>
    public static void Chord(ushort modifier, ushort key) =>
        SendInput(4, [Key(modifier, false), Key(key, false), Key(key, true), Key(modifier, true)], Marshal.SizeOf<INPUT>());

    /// <summary>Sınama: kullanıcı basmış gibi değiştiricilerle tuş (Ctrl+Alt+N).</summary>
    public static void Press(ushort[] modifiers, ushort key)
    {
        var inputs = modifiers.Select(m => Key(m, false)).Append(Key(key, false)).Append(Key(key, true)).Concat(Enumerable.Reverse(modifiers).Select(m => Key(m, true))).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void CtrlV() => SendInput(4, [Key(VK_CONTROL, false), Key(VK_V, false), Key(VK_V, true), Key(VK_CONTROL, true)], Marshal.SizeOf<INPUT>());

    /// <summary>Metni harf harf (Unicode) yazar — Gözcü işaretiyle, kanca saymaz.</summary>
    public static void TypeText(string text, bool mark = true)
    {
        var inputs = new List<INPUT>();
        foreach (var ch in text)
        {
            var down = Key(0, false, ch, unicode: true);
            var up = Key(0, true, ch, unicode: true);
            if (!mark) { down.U.ki.dwExtraInfo = IntPtr.Zero; up.U.ki.dwExtraInfo = IntPtr.Zero; }
            inputs.Add(down);
            inputs.Add(up);
        }
        if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }
}
