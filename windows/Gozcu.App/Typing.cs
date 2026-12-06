using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Hazır Yanıtlar'ın klavye dinleyicisi: ortak giriş katmanına (<see cref="InputHooks"/>, kendi iş parçacığı) abone olur,
/// kısayolları yakalar ve — yalnız sohbet uygulaması öndeyken — kullanıcının KENDİ yazdıklarını Payda ipuçları için iletir.
/// Gözcü'nün ürettiği tuşlar (GozcuMark) sayılmaz. Karakterler tuş kodundan değil, öndeki uygulamanın klavye düzeninden
/// (ToUnicodeEx) çıkar: Türkçe Q'da "ş", "/" doğru okunur.
/// Mac'teki gibi: genişletme sürerken kullanıcının bastığı tuşlar BEKLETİLİR ve yapıştırmadan sonra sırayla gönderilir
/// (hızlı yazışta silmeler kullanıcının yeni harflerini silmesin, Enter yanıttan önce gitmesin); kullanıcının fare tıklaması
/// ve OtoTıklayıcı'nın yuttuğu tetik eşleştiriciyi sıfırlar.
/// </summary>
public sealed class KeyboardWatcher : IDisposable, IInputSubscriber
{
    /// <summary>Genişletme bu süreyi aşarsa (takılırsa) bekletilen tuşlar yine gönderilir (Mac: 2 sn).</summary>
    static readonly long HoldLimit = Stopwatch.Frequency * 5 / 2;

    readonly record struct Held(int Vk, int Scan, bool Extended, string Text, IntPtr Foreground, bool Own);

    readonly object gate = new();
    readonly ReplyMatcher matcher = new();
    readonly Dispatcher dispatcher;
    readonly List<Held> held = [];
    /// <summary>Basışı yutulan tuşun bırakışı da yutulur (uygulama eşi olmayan bir bırakış görmesin).</summary>
    readonly bool[] swallowUp = new bool[256];
    IntPtr lastForeground;
    DateTime lastKey = DateTime.MinValue;
    volatile bool holding, registered, hasReplies;
    long holdUntil;

    /// <summary>Yazılan metin (ya da "\b") ve öndeki pencere — ipuçları için.</summary>
    public event Action<string, IntPtr>? Typed;
    /// <summary>Eşleşen hazır yanıt ve hedef pencere.</summary>
    public event Action<ReplyMatch, IntPtr>? Matched;
    /// <summary>Sınama: kendi penceremizde de genişlet.</summary>
    public bool AllowOwnProcess { get; set; }
    /// <summary>Genişletme sürüyor: kullanıcının tuşları bekletiliyor.</summary>
    public bool Expanding => holding;
    public bool Installed => registered && InputHooks.Shared.KeyboardReady;
    /// <summary>Sınama: son genişletmede bekletilip sonra gönderilen tuş sayısı.</summary>
    public int LastReplayed { get; private set; }

    public KeyboardWatcher(Dispatcher dispatcher) => this.dispatcher = dispatcher;

    public void Update(IEnumerable<ReadyReply> replies)
    {
        bool any;
        lock (gate)
        {
            matcher.Update(replies);
            any = !matcher.IsEmpty;
        }
        hasReplies = any;
        if (registered) InputHooks.Shared.Refresh();
    }

    public bool Install()
    {
        if (!registered)
        {
            registered = true;
            InputHooks.Shared.Add(this);
        }
        var ready = InputHooks.Shared.Sync() && InputHooks.Shared.KeyboardReady;
        if (!ready) Log.Write("klavye kancası kurulamadı");
        return ready;
    }

    public void Dispose()
    {
        if (!registered) return;
        registered = false;
        InputHooks.Shared.Remove(this);
        if (holding) EndHold();
    }

    // ---------- Ortak giriş katmanı (kanca iş parçacığı) ----------

    public int Order => 100;
    public bool WantsKeyboard => registered;
    /// <summary>Kullanıcı tıklayınca imleç başka yere gider: kısayol yarıda kalır (Mac'teki gibi). Yalnız kısayol varken.</summary>
    public bool WantsMouse => registered && hasReplies;

    public bool OnKey(in KeyInput key)
    {
        if (key.Marked || key.Vk is < 0 or > 255) return false;
        if (!key.Down)
        {
            if (!swallowUp[key.Vk]) return false;
            swallowUp[key.Vk] = false;
            return true;
        }
        if (holding)
        {
            if (Stopwatch.GetTimestamp() > Volatile.Read(ref holdUntil))
            {
                // Genişletme takıldı: bekletilenler arayüz iş parçacığında gönderilir, bu tuş normal işlenir.
                holding = false;
                dispatcher.BeginInvoke(() => EndHold());
            }
            else if (Hold(key)) return true;
        }
        return Handle(key);
    }

    public bool OnMouse(in MouseInput mouse)
    {
        if (mouse.Down && !mouse.Marked)
        {
            lock (gate) matcher.Reset();
        }
        return false;
    }

    public void OnSwallowed()
    {
        lock (gate) matcher.Reset();
    }

    static bool Down(int vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    static bool IsModifier(int vk) => vk is Native.VK_SHIFT or Native.VK_CONTROL or Native.VK_MENU or Native.VK_LWIN or Native.VK_RWIN
        or (>= 0xA0 and <= 0xA5) or Native.VK_CAPITAL;

    /// <summary>Ctrl / Alt / Win ile basılan tuş kısayoldur, metin değil (AltGr = sağ Alt + Ctrl metindir: Türkçe Q'da @, €).</summary>
    static bool Chord()
    {
        var ctrl = Down(Native.VK_CONTROL);
        var alt = Down(Native.VK_MENU);
        var altGr = Down(Native.VK_RMENU) && ctrl;
        return (ctrl || alt) && !altGr || Down(Native.VK_LWIN) || Down(Native.VK_RWIN);
    }

    /// <summary>Genişletme sürerken yazı tuşunu bekletir. Değiştiriciler ve kısayollar geçer (gerçek tuş durumu bozulmasın).</summary>
    bool Hold(in KeyInput key)
    {
        if (IsModifier(key.Vk) || Chord()) return false;
        var foreground = Native.GetForegroundWindow();
        var own = Native.ProcessId(foreground) == (uint)System.Environment.ProcessId;
        var text = key.Vk switch
        {
            Native.VK_BACK => "\b",
            Native.VK_RETURN => "\n",
            Native.VK_TAB => "\t",
            Native.VK_PACKET => ((char)key.Scan).ToString(),
            _ => Translate(key, foreground),
        };
        lock (gate)
        {
            if (!holding) return false;
            held.Add(new Held(key.Vk, key.Scan, key.Extended, text, foreground, own));
        }
        swallowUp[key.Vk] = true;
        return true;
    }

    /// <summary>true → tuş hedefe gönderilmez (kısayol tamamlandı).</summary>
    bool Handle(in KeyInput key)
    {
        var foreground = Native.GetForegroundWindow();
        var own = Native.ProcessId(foreground) == (uint)System.Environment.ProcessId;
        var vk = key.Vk;
        string text;
        lock (gate)
        {
            if (foreground != lastForeground || DateTime.Now - lastKey > TimeSpan.FromSeconds(45)) matcher.Reset();
            lastForeground = foreground;
            lastKey = DateTime.Now;
            if (vk == Native.VK_BACK)
            {
                matcher.Backspace();
                text = "\b";
            }
            else if (Chord())
            {
                matcher.Reset();   // kısayol (Ctrl+V vb.), metin değil
                return false;
            }
            else
            {
                text = vk switch
                {
                    Native.VK_PACKET => ((char)key.Scan).ToString(),
                    Native.VK_RETURN => "\n",
                    Native.VK_TAB => "\t",
                    _ => Translate(key, foreground),
                };
                if (text.Length == 0)
                {
                    if (!IsModifier(vk)) matcher.Reset();
                    return false;
                }
                if (text.Any(char.IsControl) && text is not ("\n" or "\t")) { matcher.Reset(); return false; }
                if (!own || AllowOwnProcess)
                {
                    var match = matcher.Type(text);
                    if (match is not null && Matched is not null)
                    {
                        // Genişletme bu tuşla başlar: arkasından gelen tuşlar hemen bekletilir (arayüz iş parçacığını beklemeden).
                        holding = true;
                        held.Clear();
                        Volatile.Write(ref holdUntil, Stopwatch.GetTimestamp() + HoldLimit);
                        swallowUp[vk] = true;
                        dispatcher.BeginInvoke(() => Matched?.Invoke(match, foreground));
                        return true;
                    }
                }
            }
        }
        if (text != "\t") Raise(text, foreground, own);
        return false;
    }

    void Raise(string text, IntPtr foreground, bool own)
    {
        if (own) return;
        dispatcher.BeginInvoke(() => Typed?.Invoke(text, foreground));
    }

    static string Translate(in KeyInput key, IntPtr foreground)
    {
        var state = new byte[256];
        foreach (var vk in new[] { Native.VK_SHIFT, Native.VK_LSHIFT, Native.VK_RSHIFT, Native.VK_CONTROL, Native.VK_LCONTROL,
                     Native.VK_RCONTROL, Native.VK_MENU, Native.VK_LMENU, Native.VK_RMENU })
            if (Down(vk)) state[vk] = 0x80;
        if ((Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0) state[Native.VK_CAPITAL] = 0x01;
        var layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(foreground, out _));
        var buffer = new StringBuilder(8);
        // 0x4: klavye durumunu DEĞİŞTİRME (ölü tuşlar — ^ ` ¨ — kullanıcının yazısını bozmasın; Windows 10 1607+).
        var count = Native.ToUnicodeEx((uint)key.Vk, (uint)key.Scan, state, buffer, buffer.Capacity, 0x4, layout);
        return count > 0 ? buffer.ToString(0, count) : "";
    }

    // ---------- Genişletme sırasında bekletme (arayüz iş parçacığı) ----------

    /// <summary>Kancanın dışından başlayan genişletme (sınama, zincir) için bekletmeyi açar.</summary>
    public void BeginHold()
    {
        lock (gate)
        {
            if (!holding) held.Clear();
            holding = true;
            Volatile.Write(ref holdUntil, Stopwatch.GetTimestamp() + HoldLimit);
        }
    }

    /// <summary>
    /// Bekletilen tuşları sırayla (Gözcü işaretiyle) gönderir. Mac'teki gibi: aralarında yeni bir kısayol tamamlanırsa o
    /// döndürülür, kalanlar beklemeye devam eder.
    /// </summary>
    public (ReplyMatch Match, IntPtr Foreground)? EndHold()
    {
        lock (gate)
        {
            if (!holding && held.Count == 0) return null;
            matcher.Reset();
        }
        var replayed = 0;
        while (true)
        {
            List<Held> items;
            lock (gate)
            {
                if (held.Count == 0)
                {
                    holding = false;
                    LastReplayed = replayed;
                    return null;
                }
                items = [.. held];
                held.Clear();
            }
            var inputs = new List<Native.INPUT>();
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                ReplyMatch? match = null;
                lock (gate)
                {
                    if (item.Text == "\b") matcher.Backspace();
                    else if (item.Text.Length == 0 || item.Text.Any(char.IsControl) && item.Text is not ("\n" or "\t")) matcher.Reset();
                    else if (!item.Own || AllowOwnProcess) match = matcher.Type(item.Text);
                }
                if (match is not null)
                {
                    Send(inputs);
                    lock (gate)
                    {
                        held.InsertRange(0, items.Skip(i + 1));
                        holding = true;
                        Volatile.Write(ref holdUntil, Stopwatch.GetTimestamp() + HoldLimit);
                    }
                    LastReplayed = replayed;
                    return (match, item.Foreground);
                }
                Replay(inputs, item);
                replayed++;
                if (item.Text.Length > 0 && item.Text != "\t") Raise(item.Text, item.Foreground, item.Own);
            }
            Send(inputs);
        }
    }

    /// <summary>Zincirdeki bir sonraki kısayolu genişletir (Shell'deki gibi Matched üzerinden: ipucu kaydı da olur).</summary>
    public void RaiseMatched(ReplyMatch match, IntPtr foreground) => dispatcher.BeginInvoke(() => Matched?.Invoke(match, foreground));

    static void Replay(List<Native.INPUT> inputs, Held item)
    {
        switch (item.Text)
        {
            case "\b": TypingInput.AddKey(inputs, Native.VK_BACK, 0, false); break;
            case "\n": TypingInput.AddKey(inputs, Native.VK_RETURN, 0, false); break;
            case "\t": TypingInput.AddKey(inputs, Native.VK_TAB, 0, false); break;
            case "": TypingInput.AddKey(inputs, item.Vk, item.Scan, item.Extended); break;
            default: TypingInput.AddText(inputs, item.Text); break;
        }
    }

    static void Send(List<Native.INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
        inputs.Clear();
    }
}

/// <summary>Gözcü işaretli tuş olayları (bekletilen tuşları yeniden göndermek için).</summary>
static class TypingInput
{
    const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

    static Native.INPUT Key(int vk, int scan, uint flags) => new()
    {
        type = Native.INPUT_KEYBOARD,
        U = new Native.InputUnion { ki = new Native.KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)scan, dwFlags = flags, dwExtraInfo = Native.GozcuMark } },
    };

    public static void AddKey(List<Native.INPUT> inputs, int vk, int scan, bool extended)
    {
        var flags = extended ? KEYEVENTF_EXTENDEDKEY : 0;
        inputs.Add(Key(vk, scan, flags));
        inputs.Add(Key(vk, scan, flags | Native.KEYEVENTF_KEYUP));
    }

    public static void AddText(List<Native.INPUT> inputs, string text)
    {
        foreach (var ch in text)
        {
            inputs.Add(Key(0, ch, Native.KEYEVENTF_UNICODE));
            inputs.Add(Key(0, ch, Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP));
        }
    }
}

/// <summary>
/// Hazır yanıtı hedef uygulamaya yerleştirir: kısa bekle → kısayolu tek tek sil → panodan yapıştır → sonlandırıcı (Enter/Tab
/// gerçek tuşla) → bekletilen tuşları gönder → panoyu geri koy (bu arada kullanıcı yeni bir şey kopyaladıysa ona dokunma).
/// (Mac dersi: anlık silme+yapıştırma bazı uygulamalarda kısayol harfi bırakıyordu; tuş tuş yazma otomatik düzeltmeye takılıyordu.)
/// </summary>
public static class Expander
{
    public static async Task ExpandAsync(ReplyMatch match, KeyboardWatcher watcher)
    {
        watcher.BeginHold();
        (ReplyMatch Match, IntPtr Foreground)? next = null;
        var released = false;
        try
        {
            await Task.Delay(40);
            for (var i = 0; i < match.DeleteCount; i++)
            {
                Native.Tap(Native.VK_BACK);
                await Task.Delay(12);
            }
            using var turn = await ClipboardGate.EnterAsync();
            if (turn is null) { Log.Write("hazır yanıt: pano başka bir işte (zaman aşımı)"); return; }
            var saved = ClipboardSnapshot.Take();
            if (!ClipboardSnapshot.TrySetText(match.Content)) { Log.Write("hazır yanıt: pano meşgul"); return; }
            var ours = ClipboardSnapshot.Sequence;
            await Task.Delay(30);
            Native.CtrlV();
            await Task.Delay(60);
            switch (match.Trailing)
            {
                // Mac'teki gibi gerçek tuş: Unicode "\n" çoğu sohbet uygulamasında Enter sayılmaz.
                case "\n": Native.Tap(Native.VK_RETURN); break;
                case "\t": Native.Tap(Native.VK_TAB); break;
                case { Length: > 0 } trailing: Native.TypeText(trailing); break;
            }
            await Task.Delay(40);
            next = watcher.EndHold();
            released = true;
            await Task.Delay(450);
            if (ClipboardSnapshot.Sequence == ours) saved.Restore();
            else Log.Write("hazır yanıt: pano bu arada değişti; kullanıcının yeni kopyasına dokunulmadı");
        }
        finally
        {
            if (!released) next = watcher.EndHold();
            if (next is { } chained) watcher.RaiseMatched(chained.Match, chained.Foreground);
        }
    }
}

/// <summary>
/// Panoyu geçici kullanan işler (Hazır Yanıtlar, Noktalama düzeltici) SIRAYLA çalışır: biri panoyu geri koymadan öbürü
/// panoya dokunmaz. Yoksa ikinci iş birincinin geçici metnini "kullanıcının panosu" diye saklar, yanlış metni yapıştırır ve
/// sonunda kullanıcının panosunda yanıt metni kalır.
/// </summary>
public static class ClipboardGate
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static int waits;

    /// <summary>Sırasını beklemek zorunda kalan iş sayısı (sınama).</summary>
    public static int Waits => Volatile.Read(ref waits);
    public static bool Busy => Gate.CurrentCount == 0;

    /// <summary>Sıra gelince bırakılacak nesne; süre dolarsa null. Arayüz iş parçacığından çağrılır (pano STA ister).</summary>
    public static async Task<IDisposable?> EnterAsync(int timeoutMs = 4000)
    {
        if (!Gate.Wait(0))
        {
            Interlocked.Increment(ref waits);
            if (!await Gate.WaitAsync(timeoutMs)) return null;
        }
        return new Turn();
    }

    sealed class Turn : IDisposable
    {
        int released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) Gate.Release();
        }
    }
}

/// <summary>Panonun eski içeriğini (tüm biçimleriyle, sırasıyla) saklayıp geri koyar.</summary>
public sealed class ClipboardSnapshot
{
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    readonly List<(string Format, object Data)> items = [];

    /// <summary>Pano her değiştiğinde artan sayı: geri koymadan önce panonun hâlâ bizim metnimizi taşıdığını anlamak için.</summary>
    public static uint Sequence => GetClipboardSequenceNumber();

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
            catch (Exception e) { Log.Write("pano okunamadı: " + e.GetType().Name); break; }
        }
        return snapshot;
    }

    public static bool TrySetText(string text)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true); return true; }
            catch (COMException) { Thread.Sleep(25); }
            catch (Exception e) { Log.Write("panoya yazılamadı: " + e.GetType().Name); return false; }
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
