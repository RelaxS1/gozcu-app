using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Noktalama düzeltici (Mac'teki ⌃V'nin Windows karşılığı): kullanıcının seçtiği genel kısayola basılınca öndeki
/// uygulamadaki SEÇİLİ metin Almanca cümle kuralına göre düzeltilir. Seçim Ctrl+C ile alınır, düzeltilmiş metin
/// Ctrl+V ile yerine konur; panonun eski içeriği (tüm biçimleriyle) sonra geri konur. Metin günlüğe yazılmaz.
/// </summary>
public sealed class SentenceFixer : IDisposable
{
    const int HotkeyId = 0x4743;
    const int WM_HOTKEY = 0x0312;
    const uint MOD_NOREPEAT = 0x4000;
    const ushort VK_C = 0x43;

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    readonly HwndSource window;
    bool registered;
    bool running;
    public Shortcut? Active { get; private set; }
    /// <summary>Kısayol basıldı (sınama sayar).</summary>
    public event Action? Pressed;
    /// <summary>true → bu basış yok sayılır (OtoTıklayıcı kısayolun tuşunu tekrarlarken).</summary>
    public Func<bool>? Ignore { get; set; }

    public SentenceFixer()
    {
        window = new HwndSource(new HwndSourceParameters("Gozcu.Noktalama") { Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) });
        window.AddHook(Hook);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            // OtoTıklayıcı kısayolun tuşunu tekrarlıyorsa her tekrar Ctrl+C / Ctrl+V'yi tetiklemesin.
            if (Ignore?.Invoke() == true) { Log.Write("noktalama: OtoTıklayıcı aynı tuşu tekrarlarken kısayol yok sayıldı"); return IntPtr.Zero; }
            Pressed?.Invoke();
            _ = RunLoggedAsync();
        }
        return IntPtr.Zero;
    }

    async Task RunLoggedAsync()
    {
        try { await RunAsync(); }
        catch (Exception e) { Log.Write("noktalama: beklenmeyen hata " + e.GetType().Name); }
    }

    /// <summary>Kısayolu (yeniden) kaydeder. Hata metni ya da null.</summary>
    public string? Apply(bool enabled, Shortcut? shortcut)
    {
        if (registered) { UnregisterHotKey(window.Handle, HotkeyId); registered = false; }
        Active = null;
        if (!enabled) return null;
        if (shortcut?.Reserved is { } reserved) return reserved;
        if (shortcut is not { IsValid: true }) return "Geçerli bir kısayol seç (ör. Ctrl+Alt+N).";
        if (!RegisterHotKey(window.Handle, HotkeyId, shortcut.Modifiers | MOD_NOREPEAT, (uint)shortcut.Key))
        {
            Log.Write($"noktalama kısayolu kaydedilemedi: {shortcut} (hata {Marshal.GetLastWin32Error()})");
            return $"{shortcut} başka bir uygulamada kullanılıyor; başka bir kısayol seç.";
        }
        registered = true;
        Active = shortcut;
        Log.Write("noktalama kısayolu: " + shortcut);
        return null;
    }

    /// <summary>Seçili metni düzeltir. Sonuç: "düzeltildi", "zaten uygun", "seçim yok".</summary>
    public async Task<string> RunAsync()
    {
        if (running) return "meşgul";
        running = true;
        try
        {
            // Kullanıcı kısayolun tuşlarını bırakmadan Ctrl+C gönderilirse uygulama Ctrl+Alt+C görür.
            for (var i = 0; i < 75 && AnyModifierDown(); i++) await Task.Delay(20);
            // Hazır Yanıtlar o an panoyu kullanıyorsa onun geri koyması beklenir (yoksa geçici yanıt metni "eski pano" sanılır).
            using var turn = await ClipboardGate.EnterAsync();
            if (turn is null) { Log.Write("noktalama: pano başka bir işte (zaman aşımı)"); return "pano meşgul"; }
            var saved = ClipboardSnapshot.Take();
            var before = GetClipboardSequenceNumber();
            Native.Chord(Native.VK_CONTROL, VK_C);
            string? selected = null;
            for (var i = 0; i < 30; i++)
            {
                await Task.Delay(20);
                if (GetClipboardSequenceNumber() == before) continue;
                try { if (Clipboard.ContainsText()) { selected = Clipboard.GetText(); break; } } catch (COMException) { }
            }
            if (string.IsNullOrEmpty(selected)) { saved.Restore(); Log.Write("noktalama: seçim yok"); return "seçim yok"; }
            var fixedText = GermanSentenceFormatter.Format(selected);
            if (fixedText == selected) { saved.Restore(); Log.Write("noktalama: zaten uygun"); return "zaten uygun"; }
            if (!ClipboardSnapshot.TrySetText(fixedText)) { saved.Restore(); return "pano meşgul"; }
            var ours = GetClipboardSequenceNumber();
            await Task.Delay(30);
            Native.CtrlV();
            await Task.Delay(450);
            // Bu arada kullanıcı yeni bir şey kopyaladıysa ona dokunma (Mac'teki changeCount denetimi).
            if (GetClipboardSequenceNumber() == ours) saved.Restore();
            else Log.Write("noktalama: pano bu arada değişti; kullanıcının yeni kopyasına dokunulmadı");
            Log.Write($"noktalama: düzeltildi ({selected.Length} → {fixedText.Length} karakter)");
            return "düzeltildi";
        }
        finally { running = false; }
    }

    static bool AnyModifierDown() =>
        new[] { Native.VK_CONTROL, Native.VK_MENU, Native.VK_SHIFT, Native.VK_LWIN, Native.VK_RWIN }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

    public void Dispose()
    {
        if (registered) UnregisterHotKey(window.Handle, HotkeyId);
        registered = false;
        window.Dispose();
    }
}
