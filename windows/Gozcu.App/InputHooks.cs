using System.Diagnostics;
using System.Runtime.InteropServices;
using Gozcu.Core;
using Microsoft.Win32;

namespace Gozcu.App;

/// <summary>Ortak giriş katmanındaki klavye olayı (WH_KEYBOARD_LL). Marked: Gözcü'nün kendi ürettiği olay (Native.GozcuMark).</summary>
public readonly record struct KeyInput(int Vk, int Scan, int Flags, bool Down, bool Marked, uint Time)
{
    /// <summary>LLKHF_EXTENDED: sağ Ctrl/Alt, ok tuşları, Insert/Delete…</summary>
    public bool Extended => (Flags & 0x01) != 0;
}

/// <summary>Fare tuşu olayı (WH_MOUSE_LL). Button (Mac'teki numaralar): 0 sol, 1 sağ, 2 orta, 3 geri, 4 ileri.</summary>
public readonly record struct MouseInput(int Button, bool Down, bool Marked, uint Time);

/// <summary>Ortak giriş katmanına abone olan araç (OtoTıklayıcı, Hazır Yanıtlar).</summary>
public interface IInputSubscriber
{
    /// <summary>Küçük önce çağrılır. Mac'teki ToolInputMonitor sırası: OtoTıklayıcı (0) → Hazır Yanıtlar (100).</summary>
    int Order { get; }
    /// <summary>Klavye kancası gerekli mi (değişince <see cref="InputHooks.Refresh"/>).</summary>
    bool WantsKeyboard { get; }
    /// <summary>Fare kancası gerekli mi (değişince <see cref="InputHooks.Refresh"/>).</summary>
    bool WantsMouse { get; }
    /// <summary>Kanca iş parçacığında, hızlı olmalı. true → olay yutulur (uygulamaya ve sonraki abonelere gitmez).</summary>
    bool OnKey(in KeyInput key);
    /// <summary>Kanca iş parçacığında, hızlı olmalı. true → olay yutulur.</summary>
    bool OnMouse(in MouseInput mouse);
    /// <summary>Daha önceki bir abone olayı yuttu (Mac: OtoTıklayıcı'nın yuttuğu tetik, yanıt kısayolunun parçası sayılmaz).</summary>
    void OnSwallowed();
}

/// <summary>
/// Ortak giriş katmanı (Mac'teki ToolInputMonitor'ın Windows karşılığı): TEK klavye + TEK fare kancası, kendi yüksek
/// öncelikli iş parçacığında; araçlar abone olur. Neden:
/// 1) Kanca arayüz iş parçacığında olursa arayüz meşgulken (sayfa çizimi, pano beklemesi) her tuş/tık sistem genelinde
///    gecikir; LowLevelHooksTimeout aşılınca Windows kancayı SESSİZCE söker ve araç bir daha çalışmaz.
/// 2) Ayrı kancaların çağrılma sırası kurulma sırasına bağlıydı; burada sıra sabit (OtoTıklayıcı → Hazır Yanıtlar).
/// 3) Uzun bir GC duraklaması gibi nadir bir aşımda sökülen kanca kalıcı olmasın diye kancalar 30 sn'de bir, oturum kilidi
///    açılınca ve uykudan dönünce yeniden kurulur (önce yenisi, sonra eskisi: araya olay kaçmaz, iki kez de işlenmez).
/// Gözcü'nün ürettiği olaylar (Native.GozcuMark) abonelere Marked olarak iletilir; araçlar kendi olaylarını tetik saymaz.
/// </summary>
public sealed class InputHooks
{
    public static InputHooks Shared { get; } = new();
    /// <summary>Kancaların kendiliğinden yeniden kurulma aralığı.</summary>
    public static int RehookIntervalMs { get; set; } = 30_000;

    const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205,
        WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;
    const uint WM_QUIT = 0x0012, WM_TIMER = 0x0113, WM_APP_SYNC = 0x8000 + 0x51, WM_APP_REHOOK = 0x8000 + 0x52;

    [StructLayout(LayoutKind.Sequential)] struct MouseHookData { public int X, Y; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KeyHookData { public uint Vk, Scan, Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public Point Pt; public uint Private; }

    [DllImport("user32.dll", EntryPoint = "GetMessageW")] static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] static extern bool PeekMessage(out Msg msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint elapse, IntPtr proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr hwnd, UIntPtr id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    // Yapılardan ayırma yapmadan (GC baskısı olmadan) alan okumak için konumlar.
    static readonly int KeyExtraOffset = (int)Marshal.OffsetOf<KeyHookData>(nameof(KeyHookData.ExtraInfo));
    static readonly int MouseDataOffset = (int)Marshal.OffsetOf<MouseHookData>(nameof(MouseHookData.MouseData));
    static readonly int MouseTimeOffset = (int)Marshal.OffsetOf<MouseHookData>(nameof(MouseHookData.Time));
    static readonly int MouseExtraOffset = (int)Marshal.OffsetOf<MouseHookData>(nameof(MouseHookData.ExtraInfo));

    readonly object gate = new();
    readonly Native.LowLevelProc keyProc, mouseProc;
    readonly ManualResetEventSlim started = new(false);
    readonly List<ManualResetEventSlim> waiting = [];
    /// <summary>Kopyala-yaz dizi: kanca iş parçacığı kilitsiz okur.</summary>
    IInputSubscriber[] subscribers = [];
    Thread? thread;
    volatile uint threadId;
    // Yalnız kanca iş parçacığında değişir.
    IntPtr keyHook, mouseHook;
    volatile bool keyReady, mouseReady, failed;
    bool systemEvents;
    long keyEvents, mouseEvents, rehooks;
    int maxLatency;

    InputHooks()
    {
        keyProc = KeyProc;
        mouseProc = MouseProc;
    }

    /// <summary>Klavye kancası kurulu ve dinliyor.</summary>
    public bool KeyboardReady => keyReady;
    /// <summary>Fare kancası kurulu ve dinliyor.</summary>
    public bool MouseReady => mouseReady;
    /// <summary>Windows istenen bir kancayı kurmadı (çok nadir; "Yeniden dene").</summary>
    public bool Failed => failed;
    /// <summary>Kanca iş parçacığı (sınama: arayüz iş parçacığından ayrı olduğunu doğrular).</summary>
    public int? ThreadManagedId => thread?.ManagedThreadId;
    public long KeyEvents => Interlocked.Read(ref keyEvents);
    public long MouseEvents => Interlocked.Read(ref mouseEvents);
    /// <summary>Kancaların kaç kez yeniden kurulduğu (zamanlayıcı, kilit açılışı, uykudan dönüş).</summary>
    public long Rehooks => Interlocked.Read(ref rehooks);
    /// <summary>Son sıfırlamadan beri bir olayın oluşmasıyla kancaya ulaşması arasındaki en uzun süre (ms).</summary>
    public int MaxLatencyMs => Volatile.Read(ref maxLatency);
    public void ResetLatency() => Volatile.Write(ref maxLatency, 0);

    /// <summary>Kanca durumu değişti (kanca iş parçacığında çağrılır; dinleyen kendi iş parçacığına geçer).</summary>
    public event Action? StateChanged;

    public void Add(IInputSubscriber subscriber)
    {
        lock (gate)
        {
            if (subscribers.Contains(subscriber)) return;
            subscribers = [.. subscribers.Append(subscriber).OrderBy(s => s.Order)];
        }
        EnsureThread();
        Refresh();
    }

    public void Remove(IInputSubscriber subscriber)
    {
        lock (gate) subscribers = [.. subscribers.Where(s => !ReferenceEquals(s, subscriber))];
        Refresh();
    }

    /// <summary>Abonelerin istekleri değişti: kancalar kurulur ya da kaldırılır (beklemeden).</summary>
    public void Refresh() => Post(WM_APP_SYNC);

    /// <summary>Kancaları hemen yeniden kurar (önce yenisi, sonra eskisi).</summary>
    public void Rehook() => Post(WM_APP_REHOOK);

    /// <summary>Kancaların abonelere göre kurulmasını bekler (açılışta ve sınamada). false → süre doldu.</summary>
    public bool Sync(int timeoutMs = 2000)
    {
        EnsureThread();
        var done = new ManualResetEventSlim(false);
        lock (gate) waiting.Add(done);
        Post(WM_APP_SYNC);
        return done.Wait(timeoutMs);
    }

    /// <summary>Gözcü kapanırken: kancalar kaldırılır, iş parçacığı biter.</summary>
    public void Stop()
    {
        var current = thread;
        if (current is null) return;
        lock (gate) subscribers = [];
        Post(WM_QUIT);
        current.Join(2000);
        lock (gate)
        {
            if (thread == current) thread = null;
        }
        threadId = 0;
        started.Reset();
        try
        {
            if (systemEvents)
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                systemEvents = false;
            }
        }
        catch { }
    }

    void Post(uint message)
    {
        var id = threadId;
        if (id != 0) PostThreadMessage(id, message, IntPtr.Zero, IntPtr.Zero);
    }

    void EnsureThread()
    {
        lock (gate)
        {
            if (thread is not null) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "Gözcü giriş kancası", Priority = ThreadPriority.Highest };
            thread.Start();
            if (!systemEvents)
            {
                try
                {
                    SystemEvents.SessionSwitch += OnSessionSwitch;
                    SystemEvents.PowerModeChanged += OnPowerModeChanged;
                    systemEvents = true;
                }
                catch (Exception e) { LogLater("giriş katmanı oturum olayları: " + e.GetType().Name); }
            }
        }
        started.Wait(2000);
    }

    void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) Rehook();
    }

    void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Rehook();
    }

    static void LogLater(string line) => ThreadPool.QueueUserWorkItem(_ => Log.Write(line));

    // ---------- Kanca iş parçacığı ----------

    void Loop()
    {
        threadId = GetCurrentThreadId();
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);   // ileti kuyruğunu oluştur (PostThreadMessage için)
        started.Set();
        var timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, (uint)Math.Max(1000, RehookIntervalMs), IntPtr.Zero);
        SyncHooks(rehook: false);
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            try
            {
                switch (message.Message)
                {
                    case WM_APP_SYNC: SyncHooks(rehook: false); break;
                    case WM_APP_REHOOK:
                    case WM_TIMER: SyncHooks(rehook: true); break;
                }
            }
            catch (Exception e) { LogLater("giriş katmanı: " + e.GetType().Name); }
        }
        if (timer != UIntPtr.Zero) KillTimer(IntPtr.Zero, timer);
        if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
        if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
        keyHook = mouseHook = IntPtr.Zero;
        keyReady = mouseReady = false;
        ReleaseWaiters();
    }

    void SyncHooks(bool rehook)
    {
        var current = Volatile.Read(ref subscribers);
        bool wantKeys = false, wantMouse = false;
        foreach (var subscriber in current)
        {
            try
            {
                wantKeys |= subscriber.WantsKeyboard;
                wantMouse |= subscriber.WantsMouse;
            }
            catch { }
        }
        var problem = false;
        var renewed = false;
        keyHook = Ensure(keyHook, wantKeys, WH_KEYBOARD_LL, keyProc, rehook, ref problem, ref renewed);
        mouseHook = Ensure(mouseHook, wantMouse, WH_MOUSE_LL, mouseProc, rehook, ref problem, ref renewed);
        var changed = keyReady != (keyHook != IntPtr.Zero) || mouseReady != (mouseHook != IntPtr.Zero) || failed != problem;
        keyReady = keyHook != IntPtr.Zero;
        mouseReady = mouseHook != IntPtr.Zero;
        failed = problem;
        if (rehook && renewed) Interlocked.Increment(ref rehooks);
        ReleaseWaiters();
        if (!changed) return;
        try { StateChanged?.Invoke(); } catch (Exception e) { LogLater("giriş katmanı durum: " + e.GetType().Name); }
    }

    void ReleaseWaiters()
    {
        ManualResetEventSlim[] ready;
        lock (gate)
        {
            ready = [.. waiting];
            waiting.Clear();
        }
        foreach (var done in ready) done.Set();
    }

    static IntPtr Ensure(IntPtr current, bool want, int kind, Native.LowLevelProc proc, bool rehook, ref bool problem, ref bool renewed)
    {
        if (!want)
        {
            if (current != IntPtr.Zero) Native.UnhookWindowsHookEx(current);
            return IntPtr.Zero;
        }
        if (current != IntPtr.Zero && !rehook) return current;
        var fresh = Native.SetWindowsHookEx(kind, proc, Native.GetModuleHandle(null), 0);
        if (fresh == IntPtr.Zero)
        {
            problem = true;
            LogLater($"giriş katmanı: {(kind == WH_MOUSE_LL ? "fare" : "klavye")} kancası kurulamadı: {Marshal.GetLastWin32Error()}");
            return current;   // varsa eskisi kalsın
        }
        // Bu satırlar kanca iş parçacığında, ileti işlenmezken çalışır: iki kanca arasında hiçbir olay işlenmez.
        if (current != IntPtr.Zero) Native.UnhookWindowsHookEx(current);
        renewed = true;
        return fresh;
    }

    void Measure(uint time)
    {
        var lag = unchecked((int)((uint)Environment.TickCount - time));
        if (lag is < 0 or > 60_000) return;
        if (lag > Volatile.Read(ref maxLatency)) Volatile.Write(ref maxLatency, lag);
    }

    IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var message = (int)wParam.ToInt64();
                var down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
                if (down || message is WM_KEYUP or WM_SYSKEYUP)
                {
                    var key = new KeyInput(Marshal.ReadInt32(lParam, 0), Marshal.ReadInt32(lParam, 4), Marshal.ReadInt32(lParam, 8), down,
                        Marshal.ReadIntPtr(lParam, KeyExtraOffset) == Native.GozcuMark, unchecked((uint)Marshal.ReadInt32(lParam, 12)));
                    Interlocked.Increment(ref keyEvents);
                    Measure(key.Time);
                    if (DispatchKey(key)) return 1;
                }
            }
            catch (Exception e) { LogLater("giriş katmanı (klavye): " + e.GetType().Name); }
        }
        return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = (int)wParam.ToInt64();
            // Fare hareketi hiç incelenmez: kanca sistemin faresini yavaşlatmasın.
            if (message != WM_MOUSEMOVE)
            {
                try
                {
                    var (button, down) = message switch
                    {
                        WM_LBUTTONDOWN => (0, true), WM_LBUTTONUP => (0, false),
                        WM_RBUTTONDOWN => (1, true), WM_RBUTTONUP => (1, false),
                        WM_MBUTTONDOWN => (2, true), WM_MBUTTONUP => (2, false),
                        WM_XBUTTONDOWN => (XButton(lParam), true), WM_XBUTTONUP => (XButton(lParam), false),
                        _ => (-1, false),
                    };
                    if (button >= 0)
                    {
                        var mouse = new MouseInput(button, down, Marshal.ReadIntPtr(lParam, MouseExtraOffset) == Native.GozcuMark,
                            unchecked((uint)Marshal.ReadInt32(lParam, MouseTimeOffset)));
                        Interlocked.Increment(ref mouseEvents);
                        Measure(mouse.Time);
                        if (DispatchMouse(mouse)) return 1;
                    }
                }
                catch (Exception e) { LogLater("giriş katmanı (fare): " + e.GetType().Name); }
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    static int XButton(IntPtr lParam) => (unchecked((uint)Marshal.ReadInt32(lParam, MouseDataOffset)) >> 16) == 1 ? 3 : 4;

    bool DispatchKey(in KeyInput key)
    {
        var current = Volatile.Read(ref subscribers);
        for (var i = 0; i < current.Length; i++)
        {
            bool swallow;
            try { swallow = current[i].OnKey(key); }
            catch (Exception e) { LogLater("giriş katmanı abonesi (klavye): " + e.GetType().Name); swallow = false; }
            if (!swallow) continue;
            Swallowed(current, i);
            return true;
        }
        return false;
    }

    bool DispatchMouse(in MouseInput mouse)
    {
        var current = Volatile.Read(ref subscribers);
        for (var i = 0; i < current.Length; i++)
        {
            bool swallow;
            try { swallow = current[i].OnMouse(mouse); }
            catch (Exception e) { LogLater("giriş katmanı abonesi (fare): " + e.GetType().Name); swallow = false; }
            if (!swallow) continue;
            Swallowed(current, i);
            return true;
        }
        return false;
    }

    static void Swallowed(IInputSubscriber[] current, int by)
    {
        for (var j = by + 1; j < current.Length; j++)
        {
            try { current[j].OnSwallowed(); } catch { }
        }
    }
}

/// <summary>
/// Gözcü'nün başlattığı yardımcı süreçler (ffmpeg/ffprobe) bir Windows iş nesnesine (job) bağlanır: Gözcü nasıl kapanırsa
/// kapansın (Çıkış, güncelleme, Görev Yöneticisi'nden sonlandırma, çökme) Windows onları da kapatır; arkada CPU yiyen,
/// yarım dosya yazan sahipsiz ffmpeg kalmaz.
/// </summary>
public static class ChildProcessJob
{
    const int JobObjectExtendedLimitInformation = 9;
    const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimit info, int length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);

    static readonly Lazy<IntPtr> Job = new(Create);

    /// <summary>İş nesnesinin tutamacı süreç sonuna dek açık kalır; Gözcü bitince Windows kapatır ve bağlı süreçleri sonlandırır.</summary>
    static IntPtr Create()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) { Log.Write("iş nesnesi oluşturulamadı: " + Marshal.GetLastWin32Error()); return IntPtr.Zero; }
        var info = new ExtendedLimit { Basic = new BasicLimit { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE } };
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<ExtendedLimit>()))
            Log.Write("iş nesnesi ayarlanamadı: " + Marshal.GetLastWin32Error());
        return job;
    }

    /// <summary>Süreci Gözcü'ye bağlar. false → bağlanamadı (süreç yine çalışır; normal kapanışta ayrıca durdurulur).</summary>
    public static bool Attach(Process process)
    {
        try
        {
            var job = Job.Value;
            if (job == IntPtr.Zero) return false;
            if (AssignProcessToJobObject(job, process.Handle)) return true;
            Log.Write("süreç iş nesnesine bağlanamadı: " + Marshal.GetLastWin32Error());
        }
        catch (Exception e) { Log.Write("süreç iş nesnesi: " + e.GetType().Name); }
        return false;
    }

    public const string ProofFlag = "--is-nesnesi-kaniti";

    /// <summary>
    /// Sınama yardımcısı (gizli bayrak): uzun süren bir alt süreç başlatır, iş nesnesine bağlar, kimliğini yazar ve bekler.
    /// Sınama bu yardımcıyı zorla öldürür (çökme gibi, ProcessExit çalışmadan) ve alt sürecin de kapandığını doğrular.
    /// </summary>
    public static int ProofChild()
    {
        // Çıktı NUL'a: alt süreç, yardımcı ölünce kırılan bir boruya yazıp kendiliğinden çıkmasın (yanlış "geçti" olmasın).
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 120 127.0.0.1 >NUL")
        {
            UseShellExecute = false, CreateNoWindow = true,
        };
        using var child = Process.Start(info);
        if (child is null) return 2;
        var attached = Attach(child);
        Console.Out.WriteLine($"{child.Id} {(attached && Contains(child) ? "bagli" : "bagsiz")}");
        Console.Out.Flush();
        child.WaitForExit(120_000);
        return 0;
    }

    /// <summary>Sınama: süreç Gözcü'nün iş nesnesinde mi.</summary>
    public static bool Contains(Process process)
    {
        try { return Job.Value != IntPtr.Zero && IsProcessInJob(process.Handle, Job.Value, out var inside) && inside; }
        catch { return false; }
    }
}

/// <summary>
/// OtoTıklayıcı ile Noktalama düzelticinin aynı tuşu kullanması: alçak düzey kanca genel kısayoldan önce çalışır, yani
/// OtoTıklayıcı'nın başlatan tuşu kısayolu yutar (Noktalama sessizce ölür); tekrarlanan tuş da kısayolu her basışta
/// tetikleyip Ctrl+C / Ctrl+V seli başlatır. Değiştiricisiz (yalın F tuşu) kısayolda ikisi aynı tuşu paylaşamaz.
/// </summary>
public static class InputConflicts
{
    /// <summary>Etkin Noktalama kısayolu (kapalıysa null); Shell günceller.</summary>
    public static Shortcut? Sentence { get; set; }

    static bool Shares(RepeaterInput input, Shortcut? shortcut) =>
        shortcut is { Ctrl: false, Alt: false, Shift: false, Win: false } s && !input.IsMouse && input.Code == s.Key;

    /// <summary>OtoTıklayıcı'ya atanmak istenen tuş Noktalama kısayoluyla çakışıyorsa kullanıcıya gösterilecek metin.</summary>
    public static string? ForRepeater(RepeaterInput input, Shortcut? sentence) =>
        Shares(input, sentence) ? $"{sentence} Noktalama düzelticinin kısayolu; OtoTıklayıcı'ya başka bir tuş ata." : null;

    /// <summary>Noktalama kısayolu OtoTıklayıcı'nın başlatan ya da tekrarlanan tuşuyla çakışıyorsa uyarı metni.</summary>
    public static string? ForSentence(Shortcut shortcut, Repeater repeater)
    {
        if (Shares(repeater.Trigger, shortcut))
            return $"{shortcut} OtoTıklayıcı'nın başlatan tuşu; Noktalama için başka bir kısayol seç.";
        if (Shares(repeater.Output, shortcut))
            return $"{shortcut} OtoTıklayıcı'nın tekrarladığı tuş; Noktalama için başka bir kısayol seç.";
        return null;
    }

    /// <summary>Eski ayarlarda kalmış çakışmada: OtoTıklayıcı bu tuşu tekrarlarken gelen kısayol Noktalama'yı çalıştırmaz.</summary>
    public static bool IgnoreSentence(Repeater repeater, Shortcut? active) =>
        active is not null && repeater.IsRepeating && Shares(repeater.Output, active);
}
