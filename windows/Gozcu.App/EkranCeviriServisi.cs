using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using EkranCeviri;
using EkranCeviri.Cekirdek;
using EkranCeviri.Kisayol;

namespace Gozcu.App;

/// <summary>
/// Ekran Çeviri'nin Gözcü içindeki gövdesi (Mac'te ToolHub'ın EkranCeviriController'ı). Ayrı program, ayrı tepsi simgesi,
/// ayrı tek kopya kilidi ve ayrı güncelleme YOK: Gözcü ile birlikte güncellenir, bildirimleri Gözcü'nün tepsi balonundan
/// çıkar, dosyaları Gözcü'nün ayar kökünde durur (<c>AppPaths.Root\EkranCeviri</c>), "Yazdığımı çevir" kısayolu Gözcü'nün
/// kısayol listesinde (<see cref="Hotkeys"/>) çakışma denetimiyle kaydedilir.
/// Çeviri motoru (hafıza, canlı döngü, bekçiler) İLK KULLANIMDA kurulur: Gözcü açılışında yalnız ayar dosyası okunur ve
/// kısayol kaydedilir, açılış yavaşlamaz.
/// </summary>
public sealed class EkranCeviriServisi : ICeviriKabugu, IDisposable
{
    const int HotkeyId = 0x4543;
    const int WM_HOTKEY = 0x0312;
    const uint MOD_NOREPEAT = 0x4000;

    static EkranCeviriServisi? shared;
    /// <summary>Shell açılışta balonlu kurar; Shell'siz (sınama sayfası) ilk erişimde balonsuz kurulur.</summary>
    public static EkranCeviriServisi Shared { get => shared ??= new EkranCeviriServisi(null); set => shared = value; }
    public static bool Created => shared is not null;

    readonly Dispatcher ui;
    readonly Action<string, string>? notify;
    HwndSource? window;
    Yonetici? engine;
    Ayarlar? diskSettings;
    bool disposed;

    /// <summary>Durum değişti (motor kuruldu, kısayol, katman, bildirim): görünen sayfa tazelenir.</summary>
    public event Action? Changed;
    /// <summary>"Yazdığımı çevir" kısayoluna basıldı (sınama sayar).</summary>
    public event Action? HotkeyPressed;
    /// <summary>Sınama: kısayol yalnız sayılır, gerçek Ctrl+A/C/V gönderilmez.</summary>
    public bool HotkeyCountsOnly { get; set; }
    public string? HotkeyProblem { get; private set; }
    public (uint Mods, uint Key)? ActiveHotkey { get; private set; }
    /// <summary>Son bildirim (sayfa da gösterir; balon kaçırılırsa kaybolmasın).</summary>
    public (string Title, string Body, DateTime At)? LastNotice { get; private set; }
    /// <summary>Motorun kurulma süresi (ilk kullanım maliyeti; sınama raporlar).</summary>
    public TimeSpan? StartupTime { get; private set; }

    public EkranCeviriServisi(Action<string, string>? notify, string? folder = null)
    {
        ui = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        this.notify = notify;
        Folder = folder ?? Path.Combine(AppPaths.Root, "EkranCeviri");
        Konum.Ayarla(Folder);
        // Ekran Çeviri'nin enjekte ettiği Ctrl+A/C/V Gözcü'nün klavye kancalarında (Hazır Yanıtlar, OtoTıklayıcı) sayılmasın.
        Klavye.EkBilgi = Native.GozcuMark;
    }

    public string Folder { get; }
    public bool Loaded => engine is not null;

    /// <summary>Çeviri motoru: ilk erişimde kurulur ve başlar (yalnız arayüz iş parçacığından).</summary>
    public Yonetici Engine
    {
        get
        {
            if (engine is not null) return engine;
            ObjectDisposedException.ThrowIf(disposed, this);
            var watch = Stopwatch.StartNew();
            engine = new Yonetici(ui, this);
            engine.Basla();
            diskSettings = null;
            StartupTime = watch.Elapsed;
            Log.Write($"ekran çeviri hazır ({watch.ElapsedMilliseconds} ms)");
            Changed?.Invoke();
            return engine;
        }
    }

    /// <summary>Geçerli ayarlar (motor kurulmadıysa diskten; kısayol için motoru kurmaya gerek yok).</summary>
    public Ayarlar Settings => engine?.Ayar ?? (diskSettings ??= Ayarlar.Yukle());

    public bool OverlayOpen => engine?.KatmanAcik == true;
    public bool Busy => engine is { } e && (e.IsSuruyor || e.GidenSuruyor);
    public bool LiveOn => Settings.CanliAcik;
    public bool GermanOcrInstalled => EkranCeviri.Ekran.OcrOkuyucu.DilVarMi(Settings.OcrDili);
    public string HotkeyText => KisayolMetni.Metin(Settings.KisayolMod, Settings.KisayolTus);

    // ---------- Eylemler ----------

    /// <summary>Bölge seç ve çevir. <paramref name="returnTo"/>: seçimden sonra odağın döneceği pencere (sayfadan
    /// basılınca Gözcü'den önce öndeki sohbet).</summary>
    public void TranslateRegion(IntPtr returnTo = default)
    {
        var e = Engine;
        if (returnTo != IntPtr.Zero) e.OdakIadesi = returnTo;
        e.BolgeCevirBaslat();
        Changed?.Invoke();
    }

    /// <summary>Yazdığımı çevir: öndeki mesajlaşma uygulamasının mesaj kutusundaki Türkçe metin karşı dile çevrilip
    /// yerine konur (yanlış uygulamada çalışmaz; pano korunur).</summary>
    public void TranslateTyped() => Engine.GidenCevirBaslat();

    public void CloseOverlay()
    {
        engine?.KatmaniKapat();
        Changed?.Invoke();
    }

    public void SetLive(bool on)
    {
        var e = Engine;
        e.CanliAcik = on;
        e.Cubuk?.CanliIsaretle(on);
        Changed?.Invoke();
    }

    /// <summary>Geçiş eski programın ayarlarını kopyaladıktan sonra: ayarlar diskten yeniden okunur, motor kurulduysa
    /// bırakılır (sayfa yeniden açılınca yeni ayarlarla kurulur), kısayol yeniden kaydedilir.</summary>
    public void Reload()
    {
        diskSettings = null;
        if (engine is not null) { engine.Dispose(); engine = null; StartupTime = null; }
        ApplyHotkey();
    }

    /// <summary>Ayar değişiminin tek kapısı (Yonetici.AyarDegistir: kaydet, kısayol, ekrandakileri yeniden çevir).</summary>
    public void Change(Action<Ayarlar> change)
    {
        Engine.AyarDegistir(change);
        Changed?.Invoke();
    }

    // ---------- Kısayol (Gözcü'nün kısayol listesi) ----------

    /// <summary>"Yazdığımı çevir" kısayolunu ayara göre kaydeder; başka bir Gözcü aracı ya da başka uygulama
    /// kullanıyorsa kaydetmez ve nedenini döner (sayfa gösterir).</summary>
    public string? ApplyHotkey()
    {
        if (disposed) return null;
        Unregister();
        HotkeyProblem = null;
        var a = Settings;
        if (a.KisayolAcik)
        {
            var mods = a.KisayolMod & 0xF;
            var key = a.KisayolTus;
            var combo = KisayolMetni.Metin(mods, key);
            if (Hotkeys.OwnerOf(mods, key, Hotkeys.Translate) is { } owner)
                HotkeyProblem = Hotkeys.ConflictMessage(owner, combo);
            else
            {
                window ??= CreateWindow();
                if (Win32.RegisterHotKey(window.Handle, HotkeyId, mods | MOD_NOREPEAT, key))
                {
                    ActiveHotkey = (mods, key);
                    Hotkeys.Claim(Hotkeys.Translate, mods, key);
                    Log.Write("ekran çeviri kısayolu: " + combo);
                }
                else
                {
                    Log.Write($"ekran çeviri kısayolu kaydedilemedi: {combo} (hata {Marshal.GetLastWin32Error()})");
                    HotkeyProblem = StandaloneRunning
                        ? $"{combo} kısayolunu ayrı Ekran Çeviri programı tutuyor. Aşağıdan onu kapat."
                        : $"{combo} başka bir uygulamada kullanılıyor; başka bir kısayol seç.";
                }
            }
        }
        Changed?.Invoke();
        return HotkeyProblem;
    }

    /// <summary>Kısayolu sınar: başka bir Gözcü aracıyla çakışıyorsa nedenini döner (kaydetmeden).</summary>
    public static string? ConflictFor(uint mods, uint key) =>
        Hotkeys.OwnerOf(mods, key, Hotkeys.Translate) is { } owner ? Hotkeys.ConflictMessage(owner, KisayolMetni.Metin(mods, key)) : null;

    /// <summary>Sayfada kısayol kaydedilirken genel kısayol askıya alınır (yoksa basılan tuş kutuya hiç ulaşmaz).</summary>
    public void SuspendHotkey() => Unregister();

    void Unregister()
    {
        if (window is not null && ActiveHotkey is not null) Win32.UnregisterHotKey(window.Handle, HotkeyId);
        ActiveHotkey = null;
        Hotkeys.Release(Hotkeys.Translate);
    }

    HwndSource CreateWindow()
    {
        var source = new HwndSource(new HwndSourceParameters("Gozcu.EkranCeviri")
            { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        source.AddHook(Hook);
        return source;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY || wParam.ToInt32() != HotkeyId) return IntPtr.Zero;
        handled = true;
        try
        {
            HotkeyPressed?.Invoke();
            if (!HotkeyCountsOnly) TranslateTyped();
        }
        catch (Exception e) { Log.Write("ekran çeviri kısayolu: " + e.GetType().Name); }
        return IntPtr.Zero;
    }

    // ---------- Gözcü kabuğu (ICeviriKabugu) ----------

    public void Bilgi(string baslik, string mesaj)
    {
        LastNotice = (baslik, mesaj, DateTime.Now);
        // Gövde içerik taşıyabilir (hata iletisi): günlüğe yalnız başlık.
        Log.Write("ekran çeviri bildirimi: " + baslik);
        notify?.Invoke(baslik, mesaj);
        Changed?.Invoke();
    }

    public void KisayolDegisti() => ApplyHotkey();

    // ---------- Ayrı program ----------

    /// <summary>Ayrı (eski) Ekran Çeviri programı çalışıyor mu? Kısayolu o tutuyor olabilir.</summary>
    public static bool StandaloneRunning
    {
        get
        {
            var processes = Process.GetProcessesByName(EkranCeviriGecis.ProcessName);
            foreach (var p in processes) p.Dispose();
            return processes.Length > 0;
        }
    }

    // ---------- Pencere yardımcısı ----------

    /// <summary>Gözcü'nün (tepsi menüsü, ana pencere) arkasında kalan son uygulama penceresi: bölge seçiminden ya da
    /// "Yazdığımı çevir"den sonra odak oraya döner. Z sırasında Gözcü'ye, görev çubuğuna ve araç pencerelerine ait
    /// olmayan ilk görünür başlıklı pencere.</summary>
    public static IntPtr WindowBehindGozcu()
    {
        var own = (uint)Environment.ProcessId;
        var foreground = Native.GetForegroundWindow();
        if (Candidate(foreground, own)) return foreground;
        var hwnd = Win32.GetTopWindow(IntPtr.Zero);
        for (var i = 0; hwnd != IntPtr.Zero && i < 1024; i++, hwnd = Win32.GetWindow(hwnd, Win32.GW_HWNDNEXT))
            if (Candidate(hwnd, own)) return hwnd;
        return IntPtr.Zero;
    }

    static bool Candidate(IntPtr hwnd, uint own)
    {
        if (hwnd == IntPtr.Zero || !Win32.IsWindowVisible(hwnd) || Native.ProcessId(hwnd) == own) return false;
        if (Win32.GetWindowTextLength(hwnd) == 0) return false;
        if (((long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return false;
        if (Win32.DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return false;
        var name = new StringBuilder(64);
        Win32.GetClassName(hwnd, name, name.Capacity);
        return name.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "NotifyIconOverflowWindow");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Unregister();
        window?.Dispose();
        window = null;
        engine?.Dispose();
        engine = null;
    }

    static class Win32
    {
        public const uint GW_HWNDNEXT = 2;
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetTopWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextLengthW")] public static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] public static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
