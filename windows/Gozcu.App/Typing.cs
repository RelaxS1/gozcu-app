using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Klavye kancası (WH_KEYBOARD_LL): Hazır Yanıtlar kısayollarını yakalar ve — yalnız sohbet uygulaması öndeyken —
/// kullanıcının KENDİ yazdıklarını Payda ipuçları için iletir. Gözcü'nün ürettiği tuşlar (GozcuMark) sayılmaz.
/// Karakterler tuş kodundan değil, öndeki uygulamanın klavye düzeninden (ToUnicodeEx) çıkar: Türkçe Q'da "ş", "/" doğru okunur.
/// </summary>
public sealed class KeyboardWatcher : IDisposable
{
    readonly Native.LowLevelProc proc;
    IntPtr hook;
    readonly ReplyMatcher matcher = new();
    readonly Dispatcher dispatcher;
    IntPtr lastForeground;
    DateTime lastKey = DateTime.MinValue;

    /// <summary>Yazılan metin (ya da "\b") ve öndeki pencere — ipuçları için.</summary>
    public event Action<string, IntPtr>? Typed;
    /// <summary>Eşleşen hazır yanıt ve hedef pencere.</summary>
    public event Action<ReplyMatch, IntPtr>? Matched;
    /// <summary>Sınama: kendi penceremizde de genişlet.</summary>
    public bool AllowOwnProcess { get; set; }
    public bool Expanding { get; set; }
    public bool Installed => hook != IntPtr.Zero;

    public KeyboardWatcher(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        proc = Callback;
    }

    public void Update(IEnumerable<ReadyReply> replies) => matcher.Update(replies);

    public bool Install()
    {
        if (hook != IntPtr.Zero) return true;
        hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) Log.Write("klavye kancası kurulamadı: " + Marshal.GetLastWin32Error());
        return hook != IntPtr.Zero;
    }

    public void Dispose()
    {
        if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
        hook = IntPtr.Zero;
    }

    static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        try
        {
            var message = wParam.ToInt32();
            if (message is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN)
            {
                var info = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                if (info.dwExtraInfo != Native.GozcuMark && Handle(info)) return 1;   // tetikleyen tuş yutulur
            }
        }
        catch (Exception e) { Log.Write("kanca: " + e.GetType().Name); }
        return Native.CallNextHookEx(hook, nCode, wParam, lParam);
    }

    /// <summary>true → tuş hedefe gönderilmez (kısayol tamamlandı).</summary>
    bool Handle(Native.KBDLLHOOKSTRUCT info)
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground != lastForeground || DateTime.Now - lastKey > TimeSpan.FromSeconds(45)) matcher.Reset();
        lastForeground = foreground;
        lastKey = DateTime.Now;
        if (Expanding) return false;
        var own = Native.ProcessId(foreground) == (uint)System.Environment.ProcessId;

        var vk = (int)info.vkCode;
        if (vk == Native.VK_BACK)
        {
            matcher.Backspace();
            Raise("\b", foreground, own);
            return false;
        }
        var ctrl = Down(Native.VK_CONTROL);
        var alt = Down(Native.VK_MENU);
        var altGr = Down(Native.VK_RMENU) && ctrl;
        if ((ctrl || alt) && !altGr || Down(Native.VK_LWIN) || Down(Native.VK_RWIN))
        {
            matcher.Reset();   // kısayol (Ctrl+V vb.), metin değil
            return false;
        }

        string text;
        if (vk == Native.VK_PACKET) text = ((char)info.scanCode).ToString();
        else if (vk == Native.VK_RETURN) text = "\n";
        else
        {
            text = Translate(info, foreground);
            if (text.Length == 0)
            {
                if (vk is not (Native.VK_SHIFT or Native.VK_LSHIFT or Native.VK_RSHIFT or Native.VK_CAPITAL)) matcher.Reset();
                return false;
            }
        }
        if (text.Any(char.IsControl) && text != "\n") { matcher.Reset(); return false; }

        if (!own || AllowOwnProcess)
        {
            var match = matcher.Type(text);
            if (match is not null)
            {
                dispatcher.BeginInvoke(() => Matched?.Invoke(match, foreground));
                return true;
            }
        }
        Raise(text, foreground, own);
        return false;
    }

    void Raise(string text, IntPtr foreground, bool own)
    {
        if (own) return;
        dispatcher.BeginInvoke(() => Typed?.Invoke(text, foreground));
    }

    static string Translate(Native.KBDLLHOOKSTRUCT info, IntPtr foreground)
    {
        var state = new byte[256];
        foreach (var key in new[] { Native.VK_SHIFT, Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_CONTROL, Native.VK_LCONTROL,
                     Native.VK_RCONTROL, Native.VK_MENU, Native.VK_LMENU, Native.VK_RMENU })
            if (Down(key)) state[key] = 0x80;
        if ((Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0) state[Native.VK_CAPITAL] = 0x01;
        var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(foreground, out _));
        var buffer = new StringBuilder(8);
        // 0x4: klavye durumunu DEĞİŞTİRME (ölü tuşlar — ^ ` ¨ — kullanıcının yazısını bozmasın; Windows 10 1607+).
        var count = Native.ToUnicodeEx(info.vkCode, info.scanCode, state, buffer, buffer.Capacity, 0x4, layout);
        return count > 0 ? buffer.ToString(0, count) : "";
    }
}

/// <summary>
/// Hazır yanıtı hedef uygulamaya yerleştirir: kısa bekle → kısayolu tek tek sil → panodan yapıştır → panoyu geri koy.
/// (Mac dersi: anlık silme+yapıştırma bazı uygulamalarda kısayol harfi bırakıyordu; tuş tuş yazma otomatik düzeltmeye takılıyordu.)
/// </summary>
public static class Expander
{
    public static async Task ExpandAsync(ReplyMatch match, KeyboardWatcher watcher)
    {
        watcher.Expanding = true;
        try
        {
            await Task.Delay(40);
            for (var i = 0; i < match.DeleteCount; i++)
            {
                Native.Tap(Native.VK_BACK);
                await Task.Delay(12);
            }
            var saved = ClipboardSnapshot.Take();
            if (!ClipboardSnapshot.TrySetText(match.Content)) { Log.Write("hazır yanıt: pano meşgul"); return; }
            await Task.Delay(30);
            Native.CtrlV();
            await Task.Delay(60);
            if (!string.IsNullOrEmpty(match.Trailing)) Native.TypeText(match.Trailing);
            await Task.Delay(450);
            saved.Restore();
        }
        finally { watcher.Expanding = false; }
    }
}

/// <summary>Panonun eski içeriğini (tüm biçimleriyle, sırasıyla) saklayıp geri koyar.</summary>
public sealed class ClipboardSnapshot
{
    readonly List<(string Format, object Data)> items = [];

    public static ClipboardSnapshot Take()
    {
        var snapshot = new ClipboardSnapshot();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data is null) break;
                foreach (var format in data.GetFormats(false))
                {
                    try { if (data.GetData(format, false) is { } value) snapshot.items.Add((format, value)); } catch { }
                }
                break;
            }
            catch (COMException) { Thread.Sleep(20); }
        }
        return snapshot;
    }

    public static bool TrySetText(string text)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true); return true; }
            catch (COMException) { Thread.Sleep(25); }
        }
        return false;
    }

    static readonly string[] Plain = [DataFormats.UnicodeText, DataFormats.Text, DataFormats.Rtf, DataFormats.Html, DataFormats.FileDrop];

    public void Restore()
    {
        var onlyPlain = false;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                if (items.Count == 0) { Clipboard.Clear(); return; }
                var data = new DataObject();
                foreach (var (format, value) in items)
                {
                    if (onlyPlain && !Plain.Contains(format)) continue;
                    try { data.SetData(format, value); } catch { }
                }
                Clipboard.SetDataObject(data, true);
                return;
            }
            catch (COMException) { Thread.Sleep(25); }
            catch (Exception) { onlyPlain = true; }   // aktarılamayan biçim (ör. eski çizim): yazı biçimleriyle yeniden dene
        }
    }
}
