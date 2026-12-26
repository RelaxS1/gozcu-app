using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Windows'taki Telegram uygulaması: web sayfası yoktur, adres de yoktur. Ad pencere başlığından, kullanıcı adı sağdaki "Bilgi"
/// sütunundan okunur (kurallar: <see cref="TelegramDesktop"/>). Sütun kapalıysa Gözcü onu bir kez açar; Telegram açık kaldığını
/// kendisi hatırlar ve her sohbette o kişinin bilgisini gösterir. Mesaj içeriği okunmaz.
/// </summary>
public static partial class ChatReader
{
    /// <summary>"Bilgi" sütunu kendiliğinden açılabilir mi (ayar açık ve daha önce açılmamış)?</summary>
    public static Func<bool>? MayOpenTelegramInfo { get; set; }
    /// <summary>Sütun açıldı: bir daha kendiliğinden açılmaz (kullanıcı kapatırsa kapalı kalır).</summary>
    public static Action? TelegramInfoOpened { get; set; }

    static readonly object desktopLock = new();
    static uint infoPressedFor;
    static (IntPtr Hwnd, string Title, string? Name, string? Key) lastDesktop;

    sealed record DesktopScan(List<ScreenText> Buttons, List<AutomationElement> ButtonElements, List<ScreenText> Texts, Rect Window, int Visited);

    static ChatIdentity? ReadTelegramDesktop(IntPtr hwnd, string process, string app)
    {
        var watch = Stopwatch.StartNew();
        var trace = new StringBuilder("Telegram uygulaması · ");
        Volatile.Write(ref headerRegion, null);
        Volatile.Write(ref probe, null);
        ChatIdentity? result = null;
        try { result = ReadTelegramDesktopCore(hwnd, process, app, trace); }
        catch (Exception e) { trace.Append($"okunamadı ({e.GetType().Name}) "); }
        LastTrace = $"{DateTime.Now:HH:mm:ss} · {watch.ElapsedMilliseconds} ms · {trace}→ numara {Mask(result?.Phone)}, ad {(result?.ChatName is null ? "yok" : "var")}";
        return result;
    }

    static ChatIdentity? ReadTelegramDesktopCore(IntPtr hwnd, string process, string app, StringBuilder trace)
    {
        var title = Native.WindowTitle(hwnd);
        var names = TelegramDesktop.Names(title);
        ChatIdentity Identity(string? name, string? key) => new(process, app, title, hwnd, key, name)
        {
            IsTelegram = true,
            // Kullanıcı adı kişiye özeldir; görünen ad değildir ("Anna"). Hafıza, okunduysa ada değil buna bağlanır.
            PeerId = key is null ? null : PaydaPhone.Canonical(key),
        };
        if (names.Count == 0) { trace.Append("sohbet seçili değil ya da başlıkta ad gizli "); return null; }

        var scan = ScanDesktop(hwnd);
        var bar = TelegramDesktop.ReadTopBar(scan.Buttons);
        var (owner, key) = TelegramDesktop.FromPanel(scan.Texts, names);
        trace.Append($"{scan.Visited} öğe · {(bar.IsPerson ? "kişi" : bar.ChatOpen ? "grup/kanal/bot" : "üst şerit yok")} · ");
        if (key is null && bar.IsPerson && OpenInfoColumn(hwnd, bar, scan, trace))
        {
            for (var i = 0; i < 4 && key is null; i++)
            {
                Thread.Sleep(300);
                scan = ScanDesktop(hwnd);
                (owner, key) = TelegramDesktop.FromPanel(scan.Texts, names);
            }
        }
        // Tarama sürerken başka sohbete geçildiyse okunan karışık olabilir: bir sonraki okumaya bırakılır.
        if (Native.WindowTitle(hwnd) != title && !TelegramDesktop.Names(Native.WindowTitle(hwnd)).SequenceEqual(names))
        {
            trace.Append("okurken sohbet değişti ");
            return Identity(null, null);
        }
        (IntPtr Hwnd, string Title, string? Name, string? Key) last;
        lock (desktopLock) last = lastDesktop;
        var name = owner ?? names[0];
        if (key is not null && (last.Hwnd != hwnd || last.Key != key || last.Name != name))
        {
            // Aynı görünen adlı iki kişi arasında geçişte sütun bir an önceki kişiyi gösterebilir: yeni ad iki kez aynı okunmalı.
            Thread.Sleep(250);
            if (TelegramDesktop.FromPanel(ScanDesktop(hwnd).Texts, names).Key != key) 
            {
                trace.Append("sütun değişiyor ");
                lock (desktopLock) lastDesktop = default;   // izleyici beklemeden yeniden okur
                return Identity(name, null);
            }
        }
        if (key is null && !bar.ChatOpen)
        {
            // Mesaj seçiliyken üst şerit değişir: başlık aynıysa aynı kişidir.
            if (last.Hwnd == hwnd && last.Name is { } same && names.Contains(same)) { trace.Append("üst şerit yok, önceki okuma "); return Identity(same, last.Key); }
            return null;
        }
        if (key is null && !bar.IsPerson) return Identity(null, null);
        trace.Append(key is null ? "bilgi sütununda kullanıcı adı yok " : "bilgi sütunu okundu ");
        key ??= PaydaPhone.Detect(name);
        lock (desktopLock) lastDesktop = (hwnd, title, name, key);
        return Identity(name, key);
    }

    /// <summary>
    /// Sütunu Telegram'ın kendi "Bilgi" düğmesiyle açar. Yalnız kapalıyken (düğmenin sağında yer yokken), üç sütunun sığdığı
    /// genişlikte ve Telegram'ın her çalışmasında en çok bir kez.
    /// </summary>
    static bool OpenInfoColumn(IntPtr hwnd, TelegramDesktop.TopBar bar, DesktopScan scan, StringBuilder trace)
    {
        if (bar.InfoButton < 0) { trace.Append("bilgi düğmesi yok · "); return false; }
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        var button = scan.Buttons[bar.InfoButton];
        if (scan.Window.Right - (button.X + button.Width) > 200 * scale)
        {
            trace.Append("bilgi sütunu açık · ");
            if (MayOpenTelegramInfo?.Invoke() == true) TelegramInfoOpened?.Invoke();
            return false;
        }
        trace.Append("bilgi sütunu kapalı · ");
        // Telegram: liste 260 + sohbet 380 + bilgi 292 (window.style); daha darsa düğme sohbetin üstüne pencere açar.
        if (scan.Window.Width < 960 * scale || MayOpenTelegramInfo?.Invoke() != true) return false;
        var pid = Native.ProcessId(hwnd);
        lock (desktopLock)
        {
            if (infoPressedFor == pid) return false;
            infoPressedFor = pid;
        }
        if (!scan.ButtonElements[bar.InfoButton].TryGetCurrentPattern(InvokePattern.Pattern, out var pattern)) { trace.Append("düğmeye basılamadı · "); return false; }
        ((InvokePattern)pattern).Invoke();
        TelegramInfoOpened?.Invoke();
        trace.Append("bilgi sütunu açıldı · ");
        Log.Write("Telegram: bilgi sütunu açıldı (kullanıcı adı oradan okunur)");
        return true;
    }

    /// <summary>
    /// Pencerenin sağ yarısındaki düğme ve yazılar. Listelere girilmez (sohbet listesi, mesajlar): hem yüzlerce öğedir hem içerik
    /// okunmamalı. Qt boş adlı kapları denetim saymaz, bu yüzden ham ağaç gezilir.
    /// </summary>
    static DesktopScan ScanDesktop(IntPtr hwnd)
    {
        var cache = Cache();
        cache.TreeFilter = Automation.RawViewCondition;
        AutomationElement root;
        using (cache.Activate()) root = AutomationElement.FromHandle(hwnd);
        var window = root.Cached.BoundingRectangle;
        var scan = new DesktopScan([], [], [], window, 0);
        var middle = window.X + window.Width / 2;
        var watch = Stopwatch.StartNew();
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        var visited = 0;
        while (queue.Count > 0 && visited < 900 && watch.ElapsedMilliseconds < 700)
        {
            var (parent, depth) = queue.Dequeue();
            AutomationElementCollection children;
            try { using (cache.Activate()) children = parent.FindAll(TreeScope.Children, NotOffscreen); }
            catch { continue; }   // öğe o an kayboldu
            foreach (AutomationElement child in children)
            {
                visited++;
                if (Info(child) is not { } info) continue;
                var (frame, text, type) = info;
                if (type == ControlType.List || type == ControlType.ListItem || type == ControlType.DataItem || type == ControlType.Edit
                    || type == ControlType.Document || type == ControlType.DataGrid || type == ControlType.Table || type == ControlType.Tree) continue;
                if (!frame.IsEmpty && frame.Right < middle) continue;
                if (!frame.IsEmpty && text.Length is > 0 and < 200)
                {
                    var item = new ScreenText(text, frame.X, frame.Y, frame.Width, frame.Height);
                    if (type == ControlType.Button) { scan.Buttons.Add(item); scan.ButtonElements.Add(child); continue; }
                    if (type == ControlType.Text) { scan.Texts.Add(item); continue; }
                }
                if (depth < 24) queue.Enqueue((child, depth + 1));
            }
        }
        return scan with { Visited = visited };
    }

    /// <summary>
    /// Telegram uygulamasının sohbet listesi: her satır "Ad, …" diye okunan bir liste öğesidir; yalnız ad alınır. Ad daha önce bir
    /// kullanıcı adına ya da numaraya bağlandıysa etiket çizilir, listede iki kez geçen ad kimseye bağlanmaz.
    /// </summary>
    static List<ChatListRow> TelegramDesktopRows(IntPtr hwnd, string process, Rect window, double scale)
    {
        var cache = Cache();
        cache.TreeFilter = Automation.RawViewCondition;
        AutomationElement root;
        using (cache.Activate()) root = AutomationElement.FromHandle(hwnd);
        var watch = Stopwatch.StartNew();
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));
        var visited = 0;
        var found = new List<(string Name, Rect Frame)>();
        while (queue.Count > 0 && found.Count == 0 && visited < 600 && watch.ElapsedMilliseconds < 400)
        {
            var (parent, depth) = queue.Dequeue();
            AutomationElementCollection children;
            try { using (cache.Activate()) children = parent.FindAll(TreeScope.Children, NotOffscreen); }
            catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException) { continue; }
            foreach (AutomationElement child in children)
            {
                visited++;
                if (Info(child) is not { } info) continue;
                var (frame, text, type) = info;
                // Liste solda, satır 62 birim yüksekliğinde (dialogs.style); mesajlar sağdadır.
                if (!frame.IsEmpty && frame.Left > window.Left + 120 * scale) continue;
                if (type == ControlType.ListItem || type == ControlType.DataItem)
                {
                    if (frame.Height >= 44 * scale && frame.Height <= 100 * scale) found.Add((ChatListPerson.DesktopRowName(text), frame));
                    continue;
                }
                if (depth < 24) queue.Enqueue((child, depth + 1));
            }
        }
        var unique = ChatListPerson.UniqueNames(found.Select(f => f.Name));
        var rows = found.Where(f => unique.Contains(f.Name) && !ChatHeader.NotAName(f.Name)
                && f.Frame.Top > window.Top + 60 * scale && f.Frame.Bottom <= window.Bottom + 2 * scale)
            .Select(f => new ChatListRow(PaydaPhone.Detect(f.Name) ?? "", f.Frame, null)
                { NameKey = new ChatIdentity(process, "", "", IntPtr.Zero, null, f.Name).NameKey }).ToList();
        LastListTrace = $"Telegram uygulaması · {visited} öğe · {found.Count} satır · {rows.Count} kişi";
        return rows;
    }

    internal static List<ChatListRow> TelegramDesktopRowsForTest(IntPtr hwnd) =>
        TelegramDesktopRows(hwnd, "Telegram", AutomationElement.FromHandle(hwnd).Current.BoundingRectangle, Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0));

    /// <summary>Yalnız sınama: süreç başına bir kez kuralını ve son okumayı sıfırlar.</summary>
    internal static void ResetTelegramDesktop()
    {
        lock (desktopLock) { infoPressedFor = 0; lastDesktop = default; }
    }

    internal static ChatIdentity? ReadTelegramDesktopForTest(IntPtr hwnd) => ReadTelegramDesktop(hwnd, "Telegram", "Telegram");
}
