using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Gozcu.App;

/// <summary>
/// Tetik ya da tekrarlanacak giriş. Fare tuşları Mac'teki numaralarla: 0 sol, 1 sağ, 2 orta, 3 geri (XBUTTON1), 4 ileri (XBUTTON2).
/// Klavye tuşu Windows sanal tuş kodudur (VK).
/// </summary>
public readonly record struct RepeaterInput(bool IsMouse, int Code)
{
    public static RepeaterInput Mouse(int button) => new(true, button);
    public static RepeaterInput Key(int vk) => new(false, vk);

    static bool IsModifier(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);
    static bool IsMouseVk(int vk) => vk is 0x01 or 0x02 or 0x04 or 0x05 or 0x06;
    static bool ValidKey(int vk) => vk is > 0 and < 0xFF && !IsMouseVk(vk);

    /// <summary>Mac ile aynı: tetik orta / geri / ileri tuşu ya da (değiştirici olmayan) bir klavye tuşu.</summary>
    public bool CanTrigger => IsMouse ? Code is >= 2 and <= 4 : ValidKey(Code) && !IsModifier(Code);
    /// <summary>Tekrarlanan: sol / sağ / orta / yan tuşlar ya da bir klavye tuşu.</summary>
    public bool CanOutput => IsMouse ? Code is >= 0 and <= 4 : ValidKey(Code);

    /// <summary>Kanca iş parçacığıyla kilitsiz paylaşmak için tek sayı (-1 = yok).</summary>
    internal int Encoded => IsMouse ? Code : 1000 + Code;
    internal static RepeaterInput? Decode(int value) => value < 0 ? null : value >= 1000 ? Key(value - 1000) : Mouse(value);

    public override string ToString() => (IsMouse ? "fare:" : "tus:") + Code.ToString(CultureInfo.InvariantCulture);

    public static RepeaterInput? Parse(string? text)
    {
        var parts = (text ?? "").Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)) return null;
        return parts[0] switch { "fare" => Mouse(code), "tus" => Key(code), _ => null };
    }
}

/// <summary>Mac'teki çalışma biçimleri: "Basılı tut" (tuş basılıyken) ve "Aç / kapa" (bir basış başlatır, bir basış durdurur).</summary>
public enum RepeaterMode { Toggle, Hold }

/// <summary>OtoTıklayıcı ayarları: Gözcü'nün ayarlar.json'undan ayrı, AppPaths.Root\ototiklayici.json.</summary>
public sealed class RepeaterSettings
{
    public const double DefaultRate = 20;
    public static readonly RepeaterInput DefaultTrigger = RepeaterInput.Mouse(4);
    public static readonly RepeaterInput DefaultOutput = RepeaterInput.Mouse(0);
    public static string FilePath => Path.Combine(AppPaths.Root, "ototiklayici.json");

    public bool Enabled { get; set; }
    public RepeaterInput Trigger { get; set; } = DefaultTrigger;
    public RepeaterInput Output { get; set; } = DefaultOutput;
    public RepeaterMode Mode { get; set; } = RepeaterMode.Toggle;
    public double Rate { get; set; } = DefaultRate;

    /// <summary>Mac: saniyede 1–100 tekrar; geçersizse 20.</summary>
    public static double NormalizedRate(double rate) => double.IsFinite(rate) ? Math.Clamp(rate, 1, 100) : DefaultRate;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static RepeaterSettings Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (!File.Exists(path)) return new RepeaterSettings();
            var stored = JsonSerializer.Deserialize<RepeaterSettingsFile>(File.ReadAllText(path), Json);
            if (stored is null) return new RepeaterSettings();
            var settings = new RepeaterSettings { Enabled = stored.Enabled, Rate = NormalizedRate(stored.Rate) };
            var trigger = RepeaterInput.Parse(stored.Trigger);
            if (trigger is not null && trigger.Value.CanTrigger) settings.Trigger = trigger.Value;
            var output = RepeaterInput.Parse(stored.Output);
            if (output is not null && output.Value.CanOutput) settings.Output = output.Value;
            settings.Mode = stored.Mode == "basili-tut" ? RepeaterMode.Hold : RepeaterMode.Toggle;
            return settings;
        }
        catch (Exception e)
        {
            Log.Write("OtoTıklayıcı ayarları okunamadı: " + e.GetType().Name);
            return new RepeaterSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var stored = new RepeaterSettingsFile
            {
                Enabled = Enabled, Trigger = Trigger.ToString(), Output = Output.ToString(),
                Mode = Mode == RepeaterMode.Hold ? "basili-tut" : "ac-kapa", Rate = NormalizedRate(Rate),
            };
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(stored, Json));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) { Log.Write("OtoTıklayıcı ayarları yazılamadı: " + e.GetType().Name); }
    }
}

/// <summary>Dosyadaki biçim (Mac'teki anahtar adlarına yakın).</summary>
internal sealed class RepeaterSettingsFile
{
    [JsonPropertyName("etkin")] public bool Enabled { get; set; }
    [JsonPropertyName("tetik")] public string? Trigger { get; set; }
    [JsonPropertyName("tekrarlanan")] public string? Output { get; set; }
    [JsonPropertyName("mod")] public string? Mode { get; set; }
    [JsonPropertyName("tikSaniye")] public double Rate { get; set; } = RepeaterSettings.DefaultRate;
}

/// <summary>Tuş adları (Mac'teki RepeaterInputLabel ile aynı metinler).</summary>
public static class RepeaterLabels
{
    static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    static readonly Dictionary<int, string> Special = new()
    {
        [0x0D] = "Enter", [0x09] = "Tab", [0x20] = "Boşluk", [0x08] = "Sil", [0x2E] = "İleri Sil", [0x1B] = "Esc",
        [0x26] = "↑", [0x28] = "↓", [0x25] = "←", [0x27] = "→",
        [0x24] = "Home", [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down", [0x2D] = "Insert",
        [0x14] = "Caps Lock", [0x13] = "Pause", [0x2C] = "Print Screen", [0x91] = "Scroll Lock", [0x90] = "Num Lock", [0x5D] = "Menü",
        [0x6A] = "Numpad *", [0x6B] = "Numpad +", [0x6D] = "Numpad -", [0x6E] = "Numpad ,", [0x6F] = "Numpad /",
    };

    public static string Display(RepeaterInput input) => input.IsMouse
        ? input.Code switch
        {
            0 => "Sol tık", 1 => "Sağ tık", 2 => "Orta tık", 3 => "Geri yan tuşu", 4 => "İleri yan tuşu",
            var button => $"Fare tuşu {button + 1}",
        }
        : KeyName(input.Code);

    static string KeyName(int vk)
    {
        if (Special.TryGetValue(vk, out var name)) return name;
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        if (vk is >= 0x60 and <= 0x69) return "Numpad " + (vk - 0x60);
        try
        {
            // Klavye düzenine göre (Türkçe Q'da "Ş", "Ö" …); en üst bit ölü tuş işaretidir.
            var ch = RepeaterNative.MapVirtualKeyEx((uint)vk, 2, Native.GetKeyboardLayout(0)) & 0x7FFFFFFF;
            if (ch is > 0x20 and < 0xFFFF) return char.ToUpper((char)ch, Tr).ToString();
        }
        catch { }
        return $"Klavye tuşu {vk}";
    }
}

/// <summary>
/// OtoTıklayıcı (Mac'teki RepeaterController'ın Windows karşılığı). Ayrı bir iş parçacığında düşük düzey fare kancası
/// (WH_MOUSE_LL; tetik klavye tuşuysa WH_KEYBOARD_LL) seçilen tuşu yakalar ve yutar; tekrarlama ayrı, yüksek öncelikli bir
/// iş parçacığında yüksek çözünürlüklü zamanlayıcı + SendInput ile yapılır. Gözcü'nün ürettiği olaylar (Native.GozcuMark)
/// tetik sayılmaz. Kanca kendi iş parçacığında olduğu için arayüz meşgulken de fare gecikmez.
/// </summary>
public sealed class Repeater : IDisposable
{
    static Repeater? shared;
    /// <summary>Uygulamanın tek OtoTıklayıcı'sı (ayarlar AppPaths.Root\ototiklayici.json).</summary>
    public static Repeater Shared => shared ??= new Repeater(RepeaterSettings.Load(), RepeaterSettings.FilePath);

    sealed record Config(bool Enabled, RepeaterInput Trigger, RepeaterInput Output, RepeaterMode Mode, double Rate);
    /// <summary>Son tetik basışı (durum satırı için).</summary>
    public sealed record PressInfo(RepeaterInput Input, DateTime At);
    /// <summary>Son tekrarlama: tık sayısı ve süre.</summary>
    public sealed record RunSummary(int Count, double Seconds)
    {
        public double PerSecond => Seconds > 0 ? Count / Seconds : 0;
    }

    static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];

    readonly string? path;
    readonly RepeatEngine engine = new();
    readonly Dispatcher? dispatcher;
    readonly Native.LowLevelProc mouseProc, keyProc;
    volatile Config config;
    Thread? hookThread;
    volatile uint hookThreadId;
    // Yalnız kanca iş parçacığında değişir.
    IntPtr mouseHook, keyHook;
    readonly bool[] keysDown = new bool[256];
    volatile bool mouseReady, keyReady, hookFailed, started, capturing;
    int consumed = -1;
    int notifyPending;
    PressInfo? lastPress;
    RunSummary? lastRun;

    /// <summary>Durum değişti (arayüz iş parçacığında, birleştirilmiş).</summary>
    public event Action? Changed;

    public Repeater(RepeaterSettings settings, string? path = null)
    {
        this.path = path;
        config = new Config(settings.Enabled, settings.Trigger.CanTrigger ? settings.Trigger : RepeaterSettings.DefaultTrigger,
            settings.Output.CanOutput ? settings.Output : RepeaterSettings.DefaultOutput, settings.Mode, RepeaterSettings.NormalizedRate(settings.Rate));
        dispatcher = Application.Current?.Dispatcher;
        mouseProc = MouseCallback;
        keyProc = KeyCallback;
    }

    // ---------- Ayarlar (Mac'teki didSet davranışı: değişince tekrarlama durur, kaydedilir) ----------

    public bool Enabled
    {
        get => config.Enabled;
        set
        {
            if (value == config.Enabled) return;
            if (!value) StopRepeating();
            Update(config with { Enabled = value });
            RequestSync();
        }
    }

    public RepeaterInput Trigger
    {
        get => config.Trigger;
        set
        {
            if (!value.CanTrigger || value == config.Trigger) return;
            StopRepeating();
            Update(config with { Trigger = value });
            RequestSync();
        }
    }

    public RepeaterInput Output
    {
        get => config.Output;
        set
        {
            if (!value.CanOutput || value == config.Output) return;
            StopRepeating();
            Update(config with { Output = value });
        }
    }

    public RepeaterMode Mode
    {
        get => config.Mode;
        set
        {
            if (value == config.Mode) return;
            StopRepeating();
            Update(config with { Mode = value });
        }
    }

    /// <summary>Saniyedeki tekrar (1–100).</summary>
    public double Rate
    {
        get => config.Rate;
        set
        {
            var normalized = RepeaterSettings.NormalizedRate(value);
            if (normalized == config.Rate) return;
            StopRepeating();
            Update(config with { Rate = normalized });
        }
    }

    void Update(Config next)
    {
        config = next;
        if (path is not null)
            new RepeaterSettings { Enabled = next.Enabled, Trigger = next.Trigger, Output = next.Output, Mode = next.Mode, Rate = next.Rate }.Save(path);
        Notify();
    }

    // ---------- Durum ----------

    public bool IsRepeating => engine.Active;
    public bool Started => started;
    /// <summary>Fare kancası kurulu ve dinliyor.</summary>
    public bool HookReady => mouseReady;
    /// <summary>Tetik klavye tuşuyken klavye kancası kurulu.</summary>
    public bool KeyboardHookReady => keyReady;
    /// <summary>Windows kancayı kurmadı (çok nadir; "Yeniden dene").</summary>
    public bool HookFailed => hookFailed;
    public PressInfo? LastPress => Volatile.Read(ref lastPress);
    public RunSummary? LastRun => Volatile.Read(ref lastRun);
    /// <summary>Süren tekrarlamanın tık sayısı.</summary>
    public int CurrentCount => engine.Count;

    // ---------- Başlat / durdur ----------

    /// <summary>Kanca iş parçacığını başlatır (Gözcü açılırken bir kez).</summary>
    public void Start()
    {
        if (started) return;
        started = true;
        using var ready = new ManualResetEventSlim();
        hookThread = new Thread(() => HookLoop(ready)) { IsBackground = true, Name = "Gözcü OtoTıklayıcı kancası", Priority = ThreadPriority.Highest };
        hookThread.Start();
        ready.Wait(3000);
        try
        {
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        catch (Exception e) { Log.Write("OtoTıklayıcı oturum olayları: " + e.GetType().Name); }
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        Log.Write($"OtoTıklayıcı kancası {(mouseReady ? "kuruldu" : config.Enabled ? "KURULAMADI" : "kapalı")} (mod={(config.Mode == RepeaterMode.Hold ? "basili-tut" : "ac-kapa")})");
        Notify();
    }

    /// <summary>Kancaları kaldırır, tekrarlamayı durdurur (sınama ve kapanış).</summary>
    public void Shutdown()
    {
        if (!started) return;
        started = false;
        ResetPress();
        try
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        }
        catch { }
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        if (hookThreadId != 0) RepeaterNative.PostThreadMessage(hookThreadId, RepeaterNative.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        hookThread?.Join(2000);
        hookThread = null;
        hookThreadId = 0;
        engine.WaitReleased(100);
        Notify();
    }

    public void Dispose()
    {
        Shutdown();
        engine.Dispose();
    }

    /// <summary>Kancayı yeniden kurmayı dener.</summary>
    public void Refresh() => RequestSync();

    public void StopRepeating()
    {
        if (engine.Stop() is not { } summary) return;
        var run = new RunSummary(summary.Count, summary.Seconds);
        Volatile.Write(ref lastRun, run);
        LogLater($"OtoTıklayıcı durdu: {run.Count} tık, {run.Seconds.ToString("0.00", CultureInfo.InvariantCulture)} sn, {run.PerSecond.ToString("0.0", CultureInfo.InvariantCulture)} tık/sn");
        Notify();
    }

    /// <summary>Mac: "Varsayılan atamaya dön" — İleri yan tuşu ile sol tıklama.</summary>
    public void RestoreDefaultAssignment()
    {
        StopRepeating();
        Trigger = RepeaterSettings.DefaultTrigger;
        Output = RepeaterSettings.DefaultOutput;
    }

    /// <summary>Sayfada klavye tuşu atanırken tetik çalışmaz.</summary>
    public void SetCapturingKey(bool value)
    {
        capturing = value;
        if (value) StopRepeating();
    }

    /// <summary>Tetiksiz aç/kapat (Mac'teki toggleManually).</summary>
    public void ToggleManually()
    {
        var c = config;
        if (!c.Enabled || capturing) return;
        if (engine.Active) StopRepeating();
        else StartRepeating(c);
    }

    void StartRepeating(Config c)
    {
        if (!engine.Start(c.Rate, c.Output)) return;
        LogLater($"OtoTıklayıcı başladı: {c.Rate.ToString(CultureInfo.InvariantCulture)} tık/sn");
        Notify();
    }

    void ResetPress()
    {
        StopRepeating();
        Volatile.Write(ref consumed, -1);
        RequestSync();
    }

    void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff)
            ResetPress();
    }

    void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) ResetPress();
    }

    void OnProcessExit(object? sender, EventArgs e)
    {
        // Kapanırken basılı kalmış sol tuş bırakılsın.
        engine.Stop();
        engine.WaitReleased(100);
    }

    void Notify()
    {
        if (dispatcher is null) { Changed?.Invoke(); return; }
        if (Interlocked.Exchange(ref notifyPending, 1) == 1) return;
        dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref notifyPending, 0);
            Changed?.Invoke();
        });
    }

    /// <summary>Günlük dosyası kanca iş parçacığını bekletmesin.</summary>
    static void LogLater(string line) => ThreadPool.QueueUserWorkItem(_ => Log.Write(line));

    // ---------- Kanca iş parçacığı ----------

    void HookLoop(ManualResetEventSlim ready)
    {
        hookThreadId = RepeaterNative.GetCurrentThreadId();
        RepeaterNative.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);   // ileti kuyruğunu oluştur (PostThreadMessage için)
        SyncHooks();
        ready.Set();
        while (RepeaterNative.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            if (message.message == RepeaterNative.WM_APP_SYNC) SyncHooks();
        if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
        if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
        mouseHook = keyHook = IntPtr.Zero;
        mouseReady = keyReady = false;
    }

    void RequestSync()
    {
        var id = hookThreadId;
        if (id != 0) RepeaterNative.PostThreadMessage(id, RepeaterNative.WM_APP_SYNC, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Etkinken fare kancası; tetik klavye tuşuysa klavye kancası. Basılı bir tetik bırakılana dek kanca kalır (bırakış da yutulsun).</summary>
    void SyncHooks()
    {
        var c = config;
        var held = RepeaterInput.Decode(Volatile.Read(ref consumed));
        var wantMouse = c.Enabled || held is not null && held.Value.IsMouse;
        var wantKeys = c.Enabled && !c.Trigger.IsMouse || held is not null && !held.Value.IsMouse;
        var failed = false;
        if (wantMouse && mouseHook == IntPtr.Zero)
        {
            mouseHook = Native.SetWindowsHookEx(RepeaterNative.WH_MOUSE_LL, mouseProc, Native.GetModuleHandle(null), 0);
            if (mouseHook == IntPtr.Zero) { failed = true; LogLater("OtoTıklayıcı fare kancası kurulamadı: " + Marshal.GetLastWin32Error()); }
        }
        else if (!wantMouse && mouseHook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(mouseHook);
            mouseHook = IntPtr.Zero;
        }
        if (wantKeys && keyHook == IntPtr.Zero)
        {
            Array.Clear(keysDown);
            keyHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, keyProc, Native.GetModuleHandle(null), 0);
            if (keyHook == IntPtr.Zero) { failed = true; LogLater("OtoTıklayıcı klavye kancası kurulamadı: " + Marshal.GetLastWin32Error()); }
        }
        else if (!wantKeys && keyHook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(keyHook);
            keyHook = IntPtr.Zero;
        }
        mouseReady = mouseHook != IntPtr.Zero;
        keyReady = keyHook != IntPtr.Zero;
        hookFailed = failed;
        Notify();
    }

    IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            // Fare hareketi ve sol/sağ tık hiç incelenmez: kanca sistemin faresini yavaşlatmasın.
            if (message is RepeaterNative.WM_MBUTTONDOWN or RepeaterNative.WM_MBUTTONUP or RepeaterNative.WM_XBUTTONDOWN or RepeaterNative.WM_XBUTTONUP)
            {
                try
                {
                    var info = Marshal.PtrToStructure<RepeaterNative.MSLLHOOKSTRUCT>(lParam);
                    if (info.dwExtraInfo != Native.GozcuMark)
                    {
                        var middle = message is RepeaterNative.WM_MBUTTONDOWN or RepeaterNative.WM_MBUTTONUP;
                        var button = middle ? 2 : (info.mouseData >> 16) == RepeaterNative.XBUTTON1 ? 3 : 4;
                        var input = RepeaterInput.Mouse(button);
                        var down = message is RepeaterNative.WM_MBUTTONDOWN or RepeaterNative.WM_XBUTTONDOWN;
                        if (down ? HandlePress(input, mayStart: true) : HandleRelease(input)) return 1;   // tetik yutulur
                    }
                }
                catch (Exception e) { LogLater("OtoTıklayıcı fare kancası: " + e.GetType().Name); }
            }
        }
        return Native.CallNextHookEx(mouseHook, nCode, wParam, lParam);
    }

    IntPtr KeyCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var message = wParam.ToInt32();
                var info = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                if (info.dwExtraInfo != Native.GozcuMark && info.vkCode < 256)
                {
                    var vk = (int)info.vkCode;
                    var input = RepeaterInput.Key(vk);
                    if (message is RepeaterNative.WM_KEYUP or RepeaterNative.WM_SYSKEYUP)
                    {
                        keysDown[vk] = false;
                        if (HandleRelease(input)) return 1;
                    }
                    else if (message is RepeaterNative.WM_KEYDOWN or RepeaterNative.WM_SYSKEYDOWN)
                    {
                        var repeat = keysDown[vk];
                        keysDown[vk] = true;
                        // Basılı tutulan tuşun otomatik tekrarı yeni basış sayılmaz (Mac: keyboardEventAutorepeat).
                        if (repeat) { if (Volatile.Read(ref consumed) == input.Encoded) return 1; }
                        else if (HandlePress(input, mayStart: !ModifierDown(vk))) return 1;
                    }
                }
            }
            catch (Exception e) { LogLater("OtoTıklayıcı klavye kancası: " + e.GetType().Name); }
        }
        return Native.CallNextHookEx(keyHook, nCode, wParam, lParam);
    }

    /// <summary>Shift / Ctrl / Alt / Windows basılıyken klavye tetiği başlatmaz (Mac'teki gibi; kısayollar bozulmasın).</summary>
    bool ModifierDown(int self)
    {
        foreach (var vk in Modifiers)
            if (vk != self && (keysDown[vk] || (Native.GetAsyncKeyState(vk) & 0x8000) != 0)) return true;
        return false;
    }

    /// <summary>true → olay yutulur. Mac'teki press(_:mayStart:) ile aynı.</summary>
    bool HandlePress(RepeaterInput input, bool mayStart)
    {
        var c = config;
        if (!mayStart || !c.Enabled || capturing || input != c.Trigger)
        {
            HandleRelease(input);
            return false;
        }
        // Başka bir uygulamanın yuttuğu bırakıştan sonra da yeni basış çalışır.
        Volatile.Write(ref consumed, input.Encoded);
        Volatile.Write(ref lastPress, new PressInfo(input, DateTime.Now));
        if (c.Mode == RepeaterMode.Toggle && engine.Active) StopRepeating();
        else StartRepeating(c);
        Notify();
        return true;
    }

    bool HandleRelease(RepeaterInput input)
    {
        if (Interlocked.CompareExchange(ref consumed, -1, input.Encoded) != input.Encoded) return false;
        var c = config;
        if (c.Mode == RepeaterMode.Hold) StopRepeating();
        if (!c.Enabled) RequestSync();   // kapatıldıysa kanca artık kaldırılabilir
        return true;
    }
}

/// <summary>
/// Tekrarlayıcı (Mac'teki RepeatTimer): saniyede N basış, ilk basış hemen. Fare tuşu basılı tutma süresi
/// min(12 ms, aralığın %55'i) — oyun basışı görebilsin; klavye tuşu basılıp hemen bırakılır. Zaman kaymasın diye
/// her basış başlangıca göre hesaplanır. Kilit SendInput sırasında hiç tutulmaz (kanca iş parçacığı beklemesin).
/// </summary>
sealed class RepeatEngine : IDisposable
{
    public sealed record Summary(int Count, double Seconds);

    readonly object gate = new();
    readonly AutoResetEvent wake = new(false);
    Thread? thread;
    bool active, disposed;
    int run, count;
    double rate;
    RepeaterInput output;
    long startedAt;
    volatile bool buttonDown;

    public bool Active { get { lock (gate) return active; } }
    public int Count { get { lock (gate) return count; } }

    public bool Start(double rate, RepeaterInput output)
    {
        lock (gate)
        {
            if (active || disposed) return false;
            active = true;
            run++;
            this.rate = RepeaterSettings.NormalizedRate(rate);
            this.output = output;
            count = 0;
            startedAt = Stopwatch.GetTimestamp();
            if (thread is null)
            {
                thread = new Thread(Loop) { IsBackground = true, Name = "Gözcü OtoTıklayıcı", Priority = ThreadPriority.Highest };
                thread.Start();
            }
        }
        wake.Set();
        return true;
    }

    public Summary? Stop()
    {
        Summary summary;
        lock (gate)
        {
            if (!active) return null;
            active = false;
            run++;
            summary = new Summary(count, Stopwatch.GetElapsedTime(startedAt).TotalSeconds);
        }
        wake.Set();
        return summary;
    }

    /// <summary>Basılı fare tuşu bırakılana dek kısa süre bekler (kapanışta).</summary>
    public void WaitReleased(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (buttonDown && watch.ElapsedMilliseconds < milliseconds) Thread.Sleep(1);
    }

    void Loop()
    {
        using var timer = new HiResTimer(wake);
        while (true)
        {
            int myRun;
            double r;
            RepeaterInput o;
            lock (gate)
            {
                if (disposed) return;
                myRun = active ? run : -1;
                r = rate;
                o = output;
            }
            if (myRun < 0) { wake.WaitOne(); continue; }

            var (down, up, both) = RepeaterOutput.Build(o, mark: true);
            var interval = Stopwatch.Frequency / r;
            var hold = o.IsMouse ? Math.Min(0.012, 0.55 / r) * Stopwatch.Frequency : 0;
            double next = Stopwatch.GetTimestamp();
            while (true)
            {
                lock (gate)
                {
                    if (run != myRun) break;
                    count++;
                }
                if (hold > 0)
                {
                    buttonDown = true;
                    RepeaterOutput.Send(down);
                    timer.WaitUntil(Stopwatch.GetTimestamp() + (long)hold);   // durdurulsa da bırakış gönderilir
                    RepeaterOutput.Send(up);
                    buttonDown = false;
                }
                else RepeaterOutput.Send(both);

                next += interval;
                var now = Stopwatch.GetTimestamp();
                if (next < now - interval) next = now;   // makine takıldıysa birikmiş basışları art arda gönderme
                lock (gate) { if (run != myRun) break; }
                timer.WaitUntil((long)next);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            active = false;
            run++;
        }
        wake.Set();
    }
}

/// <summary>Yüksek çözünürlüklü bekleme (Windows 10 1803+; yoksa 1 ms zamanlayıcı çözünürlüğü). Uyandırma olayıyla kesilebilir.</summary>
sealed class HiResTimer : IDisposable
{
    sealed class NativeWait : WaitHandle
    {
        public NativeWait(IntPtr handle) { SafeWaitHandle = new SafeWaitHandle(handle, true); }
    }

    static int periodRaised;
    readonly NativeWait? timer;
    readonly WaitHandle interrupt;
    readonly WaitHandle[] handles;

    public HiResTimer(WaitHandle interrupt)
    {
        this.interrupt = interrupt;
        var handle = RepeaterNative.CreateWaitableTimerExW(IntPtr.Zero, null, RepeaterNative.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, RepeaterNative.TIMER_ALL_ACCESS);
        if (handle == IntPtr.Zero)
        {
            if (Interlocked.Exchange(ref periodRaised, 1) == 0) RepeaterNative.timeBeginPeriod(1);
            handle = RepeaterNative.CreateWaitableTimerExW(IntPtr.Zero, null, 0, RepeaterNative.TIMER_ALL_ACCESS);
        }
        timer = handle == IntPtr.Zero ? null : new NativeWait(handle);
        handles = timer is null ? [interrupt] : [timer, interrupt];
    }

    /// <summary>Stopwatch zamanına kadar bekler. true → süre doldu; false → uyandırıldı.</summary>
    public bool WaitUntil(long target)
    {
        var remaining = target - Stopwatch.GetTimestamp();
        if (remaining <= 0) return true;
        var hundredNs = Math.Max(1, remaining * 10_000_000 / Stopwatch.Frequency);
        if (timer is null) return !interrupt.WaitOne(TimeSpan.FromTicks(hundredNs));
        var due = -hundredNs;   // göreli süre
        if (!RepeaterNative.SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            return !interrupt.WaitOne(TimeSpan.FromTicks(hundredNs));
        return WaitHandle.WaitAny(handles) == 0;
    }

    public void Dispose() => timer?.Dispose();
}

/// <summary>SendInput ile tık / tuş. Gözcü'nün olayları Native.GozcuMark ile işaretlenir (kancalar kendi olayını saymaz).</summary>
public static class RepeaterOutput
{
    static readonly int Size = Marshal.SizeOf<Native.INPUT>();

    static Native.INPUT MouseEvent(uint flags, uint data, bool mark) => new()
    {
        type = RepeaterNative.INPUT_MOUSE,
        U = new Native.InputUnion { mi = new Native.MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = mark ? Native.GozcuMark : IntPtr.Zero } },
    };

    static bool Extended(int vk) => vk is (>= 0x21 and <= 0x28) or 0x2C or 0x2D or 0x2E or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5;

    static Native.INPUT KeyEvent(int vk, bool up, bool mark) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion
        {
            ki = new Native.KEYBDINPUT
            {
                // Tarama kodu da verilir: oyunlar çoğu zaman tuşu tarama kodundan okur.
                wVk = (ushort)vk, wScan = (ushort)RepeaterNative.MapVirtualKey((uint)vk, 0),
                dwFlags = (up ? Native.KEYEVENTF_KEYUP : 0) | (Extended(vk) ? RepeaterNative.KEYEVENTF_EXTENDEDKEY : 0),
                dwExtraInfo = mark ? Native.GozcuMark : IntPtr.Zero,
            },
        },
    };

    /// <summary>Basış, bırakış ve ikisi birden (klavye için tek çağrı).</summary>
    public static (Native.INPUT[] Down, Native.INPUT[] Up, Native.INPUT[] Both) Build(RepeaterInput input, bool mark)
    {
        Native.INPUT down, up;
        if (input.IsMouse)
        {
            var (downFlag, upFlag, data) = input.Code switch
            {
                0 => (RepeaterNative.MOUSEEVENTF_LEFTDOWN, RepeaterNative.MOUSEEVENTF_LEFTUP, 0u),
                1 => (RepeaterNative.MOUSEEVENTF_RIGHTDOWN, RepeaterNative.MOUSEEVENTF_RIGHTUP, 0u),
                2 => (RepeaterNative.MOUSEEVENTF_MIDDLEDOWN, RepeaterNative.MOUSEEVENTF_MIDDLEUP, 0u),
                3 => (RepeaterNative.MOUSEEVENTF_XDOWN, RepeaterNative.MOUSEEVENTF_XUP, RepeaterNative.XBUTTON1),
                _ => (RepeaterNative.MOUSEEVENTF_XDOWN, RepeaterNative.MOUSEEVENTF_XUP, RepeaterNative.XBUTTON2),
            };
            down = MouseEvent(downFlag, data, mark);
            up = MouseEvent(upFlag, data, mark);
        }
        else
        {
            down = KeyEvent(input.Code, false, mark);
            up = KeyEvent(input.Code, true, mark);
        }
        return ([down], [up], [down, up]);
    }

    public static void Send(Native.INPUT[] inputs) => Native.SendInput((uint)inputs.Length, inputs, Size);

    /// <summary>Tek basış ya da bırakış. mark: false → kullanıcının kendi tuşu gibi (sınama).</summary>
    public static void SendRaw(RepeaterInput input, bool down, bool mark)
    {
        var (d, u, _) = Build(input, mark);
        Send(down ? d : u);
    }
}

/// <summary>OtoTıklayıcı'ya özgü Win32 çağrıları (ortak Native'e dokunmadan).</summary>
static class RepeaterNative
{
    public const int WH_MOUSE_LL = 14;
    public const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    public const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    public const uint WM_QUIT = 0x0012, WM_APP_SYNC = 0x8000 + 0x4F;
    public const uint INPUT_MOUSE = 0;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004, MOUSEEVENTF_RIGHTDOWN = 0x0008, MOUSEEVENTF_RIGHTUP = 0x0010,
        MOUSEEVENTF_MIDDLEDOWN = 0x0020, MOUSEEVENTF_MIDDLEUP = 0x0040, MOUSEEVENTF_XDOWN = 0x0080, MOUSEEVENTF_XUP = 0x0100;
    public const uint XBUTTON1 = 1, XBUTTON2 = 2;
    public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002, TIMER_ALL_ACCESS = 0x001F0003;

    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData, flags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public POINT pt; public uint lPrivate; }

    [DllImport("user32.dll", EntryPoint = "GetMessageW")] public static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] public static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)] public static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] public static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")] public static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period, IntPtr completion, IntPtr argument, bool resume);
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint period);
}
