using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>Öndeki sohbet: uygulama, pencere başlığı ve (okunabildiyse) karşı tarafın numarası.</summary>
public sealed record ChatIdentity(string ProcessName, string AppName, string WindowTitle, IntPtr Hwnd, string? Phone, string? ChatName)
{
    /// <summary>Kayıtlı kişi için hatırlanan numaranın anahtarı. Ferdium'da hesaba bağlı: iki hesaptaki aynı ad farklı kişidir.</summary>
    public string? NameKey => PeerId is { } peer ? $"{ProcessName}|{AccountKey}|tg#{peer}" : ChatName is null ? null : AccountKey.Length > 0 ? $"{ProcessName}|{AccountKey}|{ChatName}" : $"{ProcessName}|{ChatName}";
    /// <summary>Sohbet ipuçlarının bağlandığı anahtar: numara, yoksa kişi adı, yoksa pencere.</summary>
    /// <summary>Telegram Web'in kişi kimliği (adres çubuğundan). Telegram'da görünen ad benzersiz değildir; varsa hafıza buna bağlanır.</summary>
    public string? PeerId { get; init; }
    /// <summary>Numara/kullanıcı adı bu sohbetten okunmadı, daha önce yazılandan hatırlandı.</summary>
    public bool FromMemory { get; init; }
    /// <summary>Sohbet Telegram'da mı (Telegram uygulaması ya da Ferdium/tarayıcıda Telegram Web)?</summary>
    public bool IsTelegram { get; init; }

    public string ConversationKey => Phone ?? NameKey ?? $"{ProcessName}|{WindowTitle}";

    /// <summary>Hesap eşlemesi anahtarı. Ferdium başlığı "Ferdium - &lt;servis&gt; - …" → servis adı (açık WhatsApp hesabı).</summary>
    public string AccountKey => AccountOf(ProcessName, WindowTitle);

    public static string AccountOf(string processName, string windowTitle)
    {
        // Okunmamış sayısı başa eklenebilir ("(3) Ferdium - Mia - …"): hesap adı ondan etkilenmez.
        var title = Regex.Replace(windowTitle, @"^\(\d+\)\s*", "");
        var parts = title.Split(" - ").Select(p => p.Trim()).ToArray();
        if (processName.Equals("ferdium", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2 && parts[0] == "Ferdium") return parts[1];
        return "";
    }

    public string MapKey => $"{ProcessName.ToLowerInvariant()}|{AccountKey}";

    public bool SameChat(ChatIdentity? other) => other is not null && other.Hwnd == Hwnd && other.Phone == Phone && other.PeerId == PeerId
        && other.ChatName == ChatName && other.WindowTitle == WindowTitle;
}

/// <summary>Sohbet listesinde ekranda görünen bir satır (ekran pikseli).</summary>
/// <param name="Phone">Satırda okunan numara ya da (Telegram) "@ad"; Telegram'da bilinmiyorsa boş.</param>
public sealed record ChatListRow(string Phone, Rect Frame, string? Time, double? TitleRight = null)
{
    /// <summary>Telegram: kişi hafızasının anahtarı (<see cref="ChatIdentity.NameKey"/> ile aynı).</summary>
    public string? NameKey { get; init; }
    /// <summary>Telegram: kullanıcı adı olmadığı kesin.</summary>
    public bool Checked { get; init; }
}

/// <summary>
/// Sohbet uygulamasının UI Automation ağacından YALNIZ başlık şeridindeki numarayı ve listedeki satır numaralarını okur
/// (Mac'teki erişilebilirlik okumasının Windows karşılığı). Mesaj içeriği okunmaz.
///
/// WhatsApp (Windows uygulaması WebView2), Ferdium ve tarayıcıdaki WhatsApp Web aynı sayfadır: başlık, açık sohbetin
/// (yazı kutusunun bulunduğu sağ sütunun) EN ÜSTÜNDEKİ şerittir; sohbet listesi sol sütundaki tablodur.
/// </summary>
public static partial class ChatReader
{
    static readonly Dictionary<string, string> ChatApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WhatsApp"] = "WhatsApp", ["WhatsApp.Root"] = "WhatsApp", ["WhatsAppDesktop"] = "WhatsApp", ["WhatsApp Beta"] = "WhatsApp",
        ["Ferdium"] = "Ferdium", ["CokluWhatsApp"] = "Çoklu WhatsApp", ["Telegram"] = "Telegram",
    };
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi" };

    /// <summary>Sınamada kendi sahte sohbet penceremiz de sohbet sayılır.</summary>
    public static Func<string, string, bool>? ExtraChatWindow { get; set; }

    /// <summary>Son başlık okumasının maskeli özeti (Payda sayfasındaki "Okuma tanısı"; numaranın yalnız son 2 rakamı).</summary>
    public static string LastTrace { get; private set; } = "Henüz okuma yok.";

    public static (string Process, string App)? ChatApp(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        string name;
        var pid = Native.ProcessId(hwnd);
        var processName = ProcessName(pid);
        if (processName is null) return null;
        name = processName;
        var title = Native.WindowTitle(hwnd);
        if (name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            string? hosted = null;
            Native.EnumChildWindows(hwnd, (child, _) =>
            {
                var childPid = Native.ProcessId(child);
                if (childPid == pid) return true;
                var childName = ProcessName(childPid);
                if (childName is null || !childName.StartsWith("WhatsApp", StringComparison.OrdinalIgnoreCase)) return true;
                hosted = childName;
                return false;
            }, IntPtr.Zero);
            if (hosted is not null) return (hosted, "WhatsApp");
        }
        if (ChatApps.TryGetValue(name, out var app)) return (name, app);
        if (name.StartsWith("WhatsApp", StringComparison.OrdinalIgnoreCase)) return (name, "WhatsApp");
        if (Browsers.Contains(name) && title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) return (name, "WhatsApp Web");
        if (Browsers.Contains(name) && title.Contains("Telegram", StringComparison.OrdinalIgnoreCase)) return (name, "Telegram Web");
        if (ExtraChatWindow?.Invoke(name, title) == true) return (name, "Sınama");
        return null;
    }

    // HIZ: süreç adı her okumada (saniyede birkaç kez) yeniden sorulmaz; kimlik → ad 30 sn saklanır.
    static readonly Dictionary<uint, (string? Name, long At)> processNames = new();

    static string? ProcessName(uint pid)
    {
        lock (processNames)
            if (processNames.TryGetValue(pid, out var hit) && Environment.TickCount64 - hit.At < 30_000) return hit.Name;
        string? name;
        try { using var process = Process.GetProcessById((int)pid); name = process.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { name = null; }
        lock (processNames)
        {
            if (processNames.Count > 256) processNames.Clear();
            processNames[pid] = (name, Environment.TickCount64);
        }
        return name;
    }

    public static ChatIdentity? Read(IntPtr hwnd, bool refreshHeader = false)
    {
        var app = ChatApp(hwnd);
        if (app is null) return null;
        if (app.Value.App == "Telegram") return ReadTelegramDesktop(hwnd, app.Value.Process, app.Value.App);
        var title = Native.WindowTitle(hwnd);
        (string? Phone, string? Name) header = (null, null);
        lastTelegram = null;
        try { header = ReadHeader(hwnd, refreshHeader); }
        catch (Exception e) { Log.Write("başlık okunamadı: " + e.GetType().Name); }
        // ReadHeader aynı iş parçacığında çalışır; Telegram Web'in adresinden okunan kişi burada eklenir.
        var telegram = lastTelegram;
        // Başlığında "Telegram" geçen ama Telegram Web olmayan bir tarayıcı sekmesi sohbet değildir.
        if (telegram is null && app.Value.App == "Telegram Web") return null;
        var phone = telegram?.Username ?? header.Phone;
        return new ChatIdentity(app.Value.Process, app.Value.App, title, hwnd, phone, phone is null ? header.Name : null)
        {
            PeerId = telegram?.PeerId,
            IsTelegram = telegram is not null || app.Value.App.StartsWith("Telegram", StringComparison.Ordinal),
        };
    }

    static readonly PropertyCondition NotOffscreen = new(AutomationElement.IsOffscreenProperty, false);
    static readonly System.Windows.Automation.Condition Candidates = new AndCondition(new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group)), NotOffscreen);
    static readonly System.Windows.Automation.Condition EditBoxes = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), NotOffscreen);
    static readonly System.Windows.Automation.Condition Tables = new AndCondition(new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataGrid),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Table),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List)), NotOffscreen);
    static readonly System.Windows.Automation.Condition Texts = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text), NotOffscreen);

    static CacheRequest Cache()
    {
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        return cache;
    }

    static (Rect Frame, string Text, ControlType Type)? Info(AutomationElement element)
    {
        try
        {
            return ((Rect)element.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty), element.Cached.Name ?? "", element.Cached.ControlType);
        }
        catch { return null; }
    }

    static bool Inside(Rect area, Rect frame) => !frame.IsEmpty && area.Contains(new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2));

    /// <summary>
    /// Başlık: açık sohbetin sağ sütununun en üst şeridi. Sütun yazı kutusundan bulunur (yazı kutusunun sol kenarı ile sayfanın
    /// sağ kenarı arası); şerit sayfanın üstünden 90 px (ölçekli). Böylece ne soldaki liste ne de başlığın altındaki mesajlar
    /// (içlerinde başka numara olabilir) okunur. Numara varsa numara; yoksa başlıktaki kişi adı.
    /// </summary>
    public static (string? Phone, string? Name) ReadHeader(IntPtr hwnd, bool refresh = false)
    {
        var trace = new StringBuilder();
        var watch = Stopwatch.StartNew();
        try
        {
            var result = ReadHeaderCore(hwnd, trace, refresh);
            LastTrace = $"{DateTime.Now:HH:mm:ss} · {watch.ElapsedMilliseconds} ms · {trace}→ numara {Mask(result.Phone)}, ad {(result.Name is null ? "yok" : "var")}";
            return result;
        }
        catch (Exception e)
        {
            LastTrace = $"{DateTime.Now:HH:mm:ss} · {watch.ElapsedMilliseconds} ms · başlık okunamadı ({e.GetType().Name})";
            throw;
        }
    }

    sealed record HeaderRegion(IntPtr Hwnd, int Revision, long At, Rect Bounds);
    static HeaderRegion? headerRegion;

    internal static Rect? CaptureRegion(IntPtr hwnd)
    {
        var region = Volatile.Read(ref headerRegion);
        return region is not null && region.Hwnd == hwnd && region.Revision == ChatSignals.Revision
            && Stopwatch.GetElapsedTime(region.At) < TimeSpan.FromSeconds(3) ? region.Bounds : null;
    }

    static readonly Dictionary<(IntPtr Hwnd, uint Pid, string Title), long> emptyHeaderReads = new();

    static (string? Phone, string? Name) ReadHeaderCore(IntPtr hwnd, StringBuilder trace, bool refresh)
    {
        var revision = ChatSignals.Revision;
        // WhatsApp masaüstü: sayfa WebView2'nin kendi penceresinde (bkz. ChatContentWindow).
        var content = ChatContentWindow.For(hwnd, out var contentHow);
        if (contentHow.Length > 0) trace.Append(contentHow + " · ");
        var root = AutomationElement.FromHandle(content);
        var window = root.Current.BoundingRectangle;
        if (window.IsEmpty || window.Width < 200)
        {
            Volatile.Write(ref headerRegion, null);
            trace.Append("pencere küçük ");
            return (null, null);
        }
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        // Tam tarama da okuduğu öğeyi sondaya bırakır (yoksa izleyici her 90 ms'de yeniden tam okur).
        (string? Phone, string? Name) Slow(AutomationElement? doc, double? bandBottom = null)
        {
            var result = SlowHeader(root, window, scale, doc, trace, bandBottom);
            Volatile.Write(ref probe, lastHit is { } hit ? new HeaderProbe(hwnd, hit.Element, hit.Text) : null);
            lastHit = null;
            return result;
        }
        var scope = ResolvePage(hwnd, root, window, scale, trace, out var undecided);
        if (scope is null && undecided)
        {
            // Üst üste hesap sayfaları var ama açık olanı kesin değil: gizli hesabın kişisini okumaktansa okuma yok.
            Volatile.Write(ref headerRegion, null);
            Volatile.Write(ref probe, null);
            trace.Append("açık hesap kesin değil, okunmadı ");
            return (null, null);
        }
        if (scope is not null) trace.Append($"sayfa: {scope.How}{(scope.Shared ? ", üst üste sayfalar" : "")} · ");
        if (scope is not null && ReadTelegramWeb(scope, trace) is { } telegram)
        {
            lastTelegram = telegram;
            // Sohbet seçili değil ya da grup/kanal (eksi kimlik): kart açılmaz, listedeki bir ad kişi sanılmaz.
            if (telegram is { Username: null, PeerId: null } || telegram.PeerId?.StartsWith('-') == true)
            {
                Volatile.Write(ref headerRegion, null);
                Volatile.Write(ref probe, null);
                lastTelegram = null;
                return (null, null);
            }
        }
        if (scope is { Shared: true } || scope?.How == "WebView2 penceresi")
        {
            // Ferdium: nokta sorusu gizli hesaba değebilir → yalnız açık hesabın sayfasının içinde okunur.
            // WhatsApp masaüstü: nokta sorusu sayfaya hiç ulaşmaz (isabeti uygulama penceresi alır) → aynı yol.
            var head = ScopedHeader(new PageDoc(scope.Doc, "", scope.Page), scale);
            trace.Append(head.Trace);
            Volatile.Write(ref headerRegion, head.Region is { } hr ? new HeaderRegion(hwnd, revision, Stopwatch.GetTimestamp(), hr) : null);
            Volatile.Write(ref probe, head.Element is { } el ? new HeaderProbe(hwnd, el, head.ElementText ?? "") : null);
            // Yarım kalan gezintide numara yoksa bulunan "ad" başlığın kendisi olmayabilir: tam taramaya geçilir.
            // Telegram'da kişi adresten bellidir; görünen ad için bütün mesajlar taranmaz.
            if (head.Phone is not null || head.Complete || lastTelegram is not null) return (head.Phone, head.Name);
            trace.Append("gezinti yarım, tam tarama · ");
            return Slow(scope.Doc, head.BandBottom);
        }
        var active = scope?.Doc;
        if (active is not null)
        {
            // HIZLI YOL (Mac'teki isabet testi gibi): ağacı taramadan başlıktaki birkaç noktaya "burada ne var" diye sorulur.
            // Yalnız tek sayfalık pencerede: üst üste sayfa yok, nokta yanlış hesaba değemez.
            var page = scope!.Page;
            var fast = FastHeader(page, scale, trace, out var headerLeft);
            var right = Math.Min(page.Right, headerLeft + 430 * scale);
            var region = right - headerLeft >= 120 * scale && page.Height >= 96 * scale
                ? new HeaderRegion(hwnd, revision, Stopwatch.GetTimestamp(),
                    new Rect(headerLeft, page.Top + 8 * scale, right - headerLeft, 50 * scale)) : null;
            Volatile.Write(ref headerRegion, region);
            if (fast.Phone is not null || fast.Name is not null)
            {
                Volatile.Write(ref probe, lastHit is { } hit ? new HeaderProbe(hwnd, hit.Element, hit.Text) : null);
                lastHit = null;
                return fast;
            }
            Volatile.Write(ref probe, null);
        }
        else
        {
            Volatile.Write(ref headerRegion, null);
            return Slow(null);
        }

        // Bir pencere aynı başlıkla başka bir kişiye geçebilir. Yalnız sonuçsuz tarama bekletilir.
        var key = (hwnd, Native.ProcessId(hwnd), Native.WindowTitle(hwnd));
        lock (emptyHeaderReads)
        {
            if (!refresh && emptyHeaderReads.TryGetValue(key, out var recent)
                && Stopwatch.GetElapsedTime(recent).TotalMilliseconds < 500)
            {
                trace.Append("son tam tarama sonuçsuz · ");
                return (null, null);
            }
            emptyHeaderReads.Remove(key);
        }
        var slow = Slow(active);
        if (slow is (null, null))
            lock (emptyHeaderReads)
            {
                if (emptyHeaderReads.Count >= 32) emptyHeaderReads.Clear();
                emptyHeaderReads[key] = Stopwatch.GetTimestamp();
            }
        return slow;
    }

    static readonly CacheRequest PointCache = MakePointCache();

    static CacheRequest MakePointCache()
    {
        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.ProcessIdProperty);
        return cache;
    }

    /// <summary>
    /// Noktadaki öğe ve en çok <paramref name="levels"/> atası (ad, çerçeve, tür). Gözcü'nün kendi penceresi (kart) o noktayı
    /// örtüyorsa boş döner — kartın yazıları sohbet sanılmasın.
    /// </summary>
    static List<(Rect Frame, string Text, ControlType Type, AutomationElement Element)> Chain(Point point, int levels, double maxHeight = double.PositiveInfinity)
    {
        var chain = new List<(Rect, string, ControlType, AutomationElement)>();
        var own = Environment.ProcessId;
        try
        {
            AutomationElement? node;
            using (PointCache.Activate()) node = AutomationElement.FromPoint(point);
            var walker = TreeWalker.ControlViewWalker;
            for (var i = 0; i <= levels && node is not null; i++)
            {
                int pid; Rect frame; string name; ControlType type;
                try
                {
                    pid = (int)node.GetCachedPropertyValue(AutomationElement.ProcessIdProperty);
                    frame = (Rect)node.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
                    name = node.Cached.Name ?? "";
                    type = node.Cached.ControlType;
                }
                catch
                {
                    pid = node.Current.ProcessId; frame = node.Current.BoundingRectangle; name = node.Current.Name ?? ""; type = node.Current.ControlType;
                }
                if (pid == own) return [];
                if (frame.Height > maxHeight) break;
                chain.Add((frame, name, type, node));
                if (i < levels) node = walker.GetParent(node, PointCache);
            }
        }
        catch { }
        return chain;
    }

    /// <summary>
    /// Başlığı yalnız birkaç noktadan okur: sohbet sütununun sol kenarı yazı kutusundan (sayfanın altı) bulunur; başlıkta
    /// kişi adı/numarası avatarın hemen sağındadır. Numara tek başına metinse ya da başlık düğmesinin adının başındaysa alınır.
    /// </summary>
    /// <summary>Son başarılı başlık okumasının noktası ve metni (değişiklik sondası için).</summary>
    sealed record HeaderProbe(IntPtr Hwnd, AutomationElement Element, string Text);
    static HeaderProbe? probe;
    [ThreadStatic] static (AutomationElement Element, string Text)? lastHit;
    /// <summary>Sohbet sütununun sol kenarı (yazı kutusundan); sayfa çerçevesi değişmedikçe yeniden aranmaz.</summary>
    static (Rect Page, double Left)? paneCache;

    /// <summary>
    /// HIZ: tam okuma arasında yalnız numaranın okunduğu ÖĞEYE adını sorar — tek çağrı, birkaç ms. Metin değiştiyse ya da
    /// öğe kaybolduysa true (izleyici hemen tam okur). Noktaya sorulmaz: Ferdium'da nokta gizli hesaba değebilir, kart da
    /// noktayı örtebilir. Sonda yoksa true (okunmalı).
    /// </summary>
    public static bool HeaderLikelyChanged(IntPtr hwnd)
    {
        // Telegram uygulaması: açık kişi değişince pencere başlığı değişir (başlığı sormak ağaca hiç dokunmaz).
        if (ChatApp(hwnd)?.App == "Telegram")
        {
            lock (desktopLock) return lastDesktop.Hwnd != hwnd || lastDesktop.Title != Native.WindowTitle(hwnd);
        }
        var current = Volatile.Read(ref probe);
        if (current is null || current.Hwnd != hwnd) return true;
        try { return (current.Element.Current.Name ?? "") != current.Text; }
        catch { return true; }
    }

    static (string? Phone, string? Name) FastHeader(Rect page, double scale, StringBuilder trace, out double headerLeft)
    {
        double? paneLeft = paneCache is { } pc && pc.Page == page ? pc.Left : null;
        var seenTypes = paneLeft is null ? "" : "önbellek";
        foreach (var fx in paneLeft is null ? new[] { 0.75, 0.6, 0.9 } : [])
        {
            var chain = Chain(new Point(page.X + page.Width * fx, page.Bottom - 31 * scale), 4);
            if (seenTypes.Length == 0) seenTypes = string.Join(">", chain.Take(3).Select(c => TypeName(c.Type)));
            // Yazı kutusu: düzenleme alanı (contenteditable bazen Group/Document görünür) — sayfanın sağ tarafında, yazı kutusu
            // yüksekliğinde ve genişliğinde ilk öğe.
            foreach (var (frame, _, type, _) in chain)
                if ((type == ControlType.Edit || type == ControlType.Document || type == ControlType.Group || type == ControlType.Custom)
                    && frame.Width > 160 * scale && frame.Height is > 20 and < 160 && frame.X > page.X + page.Width * 0.2 && frame.Width < page.Width * 0.85)
                { paneLeft = frame.X - 105 * scale; break; }
            if (paneLeft is not null) break;
        }
        if (paneLeft is { } found) paneCache = (page, found);
        var left = paneLeft ?? page.X + page.Width * 0.36;
        headerLeft = Math.Clamp(left + 46 * scale, page.Left, page.Right);
        trace.Append($"hızlı yol · yazı kutusu {(paneLeft is null ? $"yok ({seenTypes})" : "var")} · ");
        string? name = null;
        (AutomationElement Element, string Text)? nameHit = null;
        var asked = 0;
        foreach (var dy in new[] { 22.0, 32.0 })
            foreach (var dx in new[] { 80.0, 105.0, 135.0, 175.0, 230.0 })
            {
                var point = new Point(left + dx * scale, page.Y + dy * scale);
                if (point.X >= page.Right - 8) continue;
                asked++;
                var chain = Chain(point, 4, maxHeight: 90 * scale);
                // Sonda için noktadaki EN İÇTEKİ yazılı öğe (numaranın/adın kendi metni).
                var textIndex = chain.FindIndex(c => c.Text.Length > 0);
                (AutomationElement Element, string Text)? innermost = textIndex >= 0 ? (chain[textIndex].Element, chain[textIndex].Text) : null;
                foreach (var (frame, text, type, _) in chain)
                {
                    if (text.Length == 0) continue;
                    var subject = ChatHeader.Subject(text);
                    var phone = PaydaPhone.Detect(subject) ?? (type == ControlType.Text ? null : LeadingPhone(subject));
                    if (phone is not null)
                    {
                        trace.Append($"{asked}. noktada numara ({TypeName(type)}) ");
                        lastHit = innermost;
                        return (phone, null);
                    }
                    if (name is null && type == ControlType.Text && LooksLikeName(subject)) { name = subject; nameHit = innermost; }
                    if (name is null && type == ControlType.Button && frame.Width > 120 * scale && LooksLikeName(WithoutStatus(subject))) { name = WithoutStatus(subject); nameHit = innermost; }
                }
            }
        trace.Append($"{asked} nokta, numara yok{(name is null ? "" : ", ad var")} ");
        lastHit = nameHit;
        return (null, name);
    }

    static (string? Phone, string? Name) SlowHeader(AutomationElement root, Rect window, double scale, AutomationElement? active, StringBuilder trace,
        double? bandBottom = null)
    {
        Rect band;
        if (active is { } doc)
        {
            var page = doc.Current.BoundingRectangle;
            var left = page.X + page.Width * 0.30;
            var composer = Composer(doc, page);
            if (composer is { } box) left = Math.Max(page.X + page.Width * 0.22, box.X - 140 * scale);
            // WhatsApp başlığı 59–64 px: 72 px şerit başlığı alır, altındaki ilk mesaj balonunu (merkezi daha aşağıda) almaz.
            // Başlığın gerçek alt kenarı biliniyorsa (kapsamlı okuma) şerit orada biter (küçültülmüş sayfada gün ayırıcısı).
            var height = bandBottom is { } b ? Math.Clamp(b - page.Y, 20, 100 * scale) : 72 * scale;
            band = new Rect(left, page.Y, Math.Max(10, page.Right - left), height);
            trace.Append($"açık görünüm var · yazı kutusu {(composer is null ? "yok" : "var")} · ");
        }
        else
        {
            band = new Rect(window.X + window.Width * 0.32, window.Y, window.Width * 0.68, 130 * scale);
            trace.Append("açık görünüm YOK (pencere şeridi) · ");
        }

        AutomationElementCollection found;
        using (Cache().Activate()) found = (active ?? root).FindAll(TreeScope.Descendants, Candidates);

        string? commaName = null, firstText = null, wideButton = null;
        (AutomationElement Element, string Text)? phoneHit = null, commaHit = null, textHit = null;
        var wideWidth = 0.0;
        var minNameButton = Math.Max(120 * scale, band.Width * 0.3);   // eylem düğmeleri ad değil (bkz. ScopedHeader)
        var phones = new List<string>();
        var inBand = 0;
        lastHit = null;
        foreach (AutomationElement element in found)
        {
            if (Info(element) is not { } info || info.Text.Length == 0 || !Inside(band, info.Frame)) continue;
            inBand++;
            var subject = ChatHeader.Subject(info.Text);
            // Numara ya tek başına bir metindir ya da başlık düğmesinin adının BAŞINDADIR ("+41 79 … çevrimiçi"):
            // Chromium düğmenin içindeki yazıları ayrı öğe olarak vermeyebilir, adı içerikten birleştirir.
            var phone = PaydaPhone.Detect(subject) ?? (info.Type == ControlType.Text ? null : LeadingPhone(subject));
            if (phone is not null)
            {
                if (active is not null)
                {
                    trace.Append($"şeritte {inBand}. öğe numara ({TypeName(info.Type)}) ");
                    lastHit = (element, info.Text);
                    return (phone, null);
                }
                if (!phones.Contains(phone)) phones.Add(phone);
                phoneHit ??= (element, info.Text);
                continue;
            }
            if (ChatHeader.NotAName(subject)) continue;
            if (info.Type == ControlType.Button)
            {
                if (commaName is null && info.Text.Contains(',') && LooksLikeName(subject)) { commaName = subject; commaHit = (element, info.Text); }
                if (info.Frame.Width >= minNameButton && info.Frame.Width > wideWidth) { wideWidth = info.Frame.Width; wideButton = WithoutStatus(subject); }
            }
            if (firstText is null && info.Type == ControlType.Text && LooksLikeName(subject)) { firstText = subject; textHit = (element, info.Text); }
        }
        trace.Append($"şeritte {inBand} öğe, {phones.Count} farklı numara ");
        // Açık görünüm yoksa (ör. Ferdium'da gizli hesap görünümleri karışabilir) yalnız TEK numara güvenilir.
        if (phones.Count == 1) { lastHit = phoneHit; return (phones[0], null); }
        if (phones.Count > 1) return (null, null);
        if (active is null) { lastHit = commaHit; return (null, commaName); }
        // Kayıtlı kişi: başlıktaki ad. Ayrı metinse o; değilse en geniş başlık düğmesinin adı (durum yazısı atılarak).
        var name = commaName ?? firstText ?? (wideButton is { Length: > 0 } w && LooksLikeName(w) ? w : null);
        lastHit = name is null ? null : commaName is not null ? commaHit : name == firstText ? textHit : null;
        return (null, name);
    }

    static string TypeName(ControlType type) => type.ProgrammaticName.Replace("ControlType.", "");

    static readonly Regex Leading = new(@"^\+?\d[\d \u00A0().\-]{6,20}\d");

    /// <summary>Simge adları ("default-user", "ic_verified") ya da nokta işaretleri: düğmenin adında numaradan önce gelebilir.</summary>
    static readonly Regex IconTokens = new(@"^(?:(?:[a-z0-9]+[_\-][a-z0-9_\-]*|[·•]+)\s*)+");

    /// <summary>
    /// Metnin BAŞINDAKİ numara ("+41 79 841 79 53 çevrimiçi" → +41798417953). Chromium başlık düğmesinin adını içeriğinden
    /// birleştirir; varsayılan profil simgesinin adı ("default-user") numaranın önüne düşebilir — simge adları atlanır.
    /// Grup adı (büyük harf / Türkçe harf / tiresiz kelime) atlanmaz: grupta katılımcı numarası okunmasın.
    /// </summary>
    public static string? LeadingPhone(string text)
    {
        var t = new string(text.Where(c => c is not ('\u200E' or '\u200F' or '\u202A' or '\u202B' or '\u202C' or '\u2066' or '\u2067' or '\u2068' or '\u2069')).ToArray()).Trim();
        var m = Leading.Match(t);
        if (!m.Success && IconTokens.Match(t) is { Success: true, Length: > 0 } icons) m = Leading.Match(t[icons.Length..].TrimStart());
        return m.Success ? PaydaPhone.Detect(m.Value) : null;
    }

    static readonly Regex Status = new(@"\s+(çevrimiçi|son görülme.*|yazıyor.*|ses kaydediyor.*|online|zuletzt.*|schreibt.*|tippt.*|last seen.*|typing.*|recording.*|kişi bilgi.*|grup bilgi.*|click here.*|buraya tıkla.*|hier klicken.*|klicke hier.*|cliquez.*)$", RegexOptions.IgnoreCase);

    /// <summary>Başlık düğmesinin adından durum yazısını atar ("Anna Müller son görülme bugün 14:02" → "Anna Müller").</summary>
    public static string WithoutStatus(string text)
    {
        var t = text.Trim();
        // Düğme adının başındaki simge adı ("default-user Anna Müller …") addan sayılmaz.
        if (IconTokens.Match(t) is { Success: true, Length: > 0 } icons && icons.Length < t.Length) t = t[icons.Length..].TrimStart();
        return Status.Replace(t, "").Trim();
    }

    static readonly Regex StatusWords = new(@"^(çevrimiçi|online|yazıyor|schreibt|typing|son görülme|zuletzt|last seen|kişi bilgi|grup bilgi|profil|buraya tıkla|click here|hier klicken|klicke hier|cliquez)", RegexOptions.IgnoreCase);

    /// <summary>Kişi adı gibi mi? Durum yazıları, gün ayırıcıları ("Bugün", "Dün", tarih) ve WhatsApp düğmeleri ("Engelle") değil.</summary>
    static bool LooksLikeName(string text) => text.Length is > 0 and <= 60 && !StatusWords.IsMatch(text) && !ChatHeader.NotAName(text)
        && !text.All(c => char.IsDigit(c) || char.IsPunctuation(c) || char.IsWhiteSpace(c));

    /// <summary>Açık sohbetin yazı kutusu: sayfanın alt yarısında, sağ tarafta duran düzenleme alanı.</summary>
    static Rect? Composer(AutomationElement doc, Rect page)
    {
        try
        {
            AutomationElementCollection boxes;
            using (Cache().Activate()) boxes = doc.FindAll(TreeScope.Descendants, EditBoxes);
            Rect? best = null;
            foreach (AutomationElement box in boxes)
            {
                if (Info(box) is not { } info || info.Frame.IsEmpty) continue;
                var f = info.Frame;
                if (f.Y + f.Height / 2 < page.Y + page.Height * 0.6 || f.X + f.Width / 2 < page.X + page.Width * 0.3) continue;
                if (best is null || f.Width > best.Value.Width) best = f;
            }
            return best;
        }
        catch { return null; }
    }

    /// <summary>Tanı paketi için açık sayfa (çok hesaplı pencerede yalnız açık hesabınki).</summary>
    public static AutomationElement? ActiveDocument(IntPtr hwnd, AutomationElement root, Rect window) =>
        ResolvePage(hwnd, root, window, Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0), null, out _)?.Doc;

    static readonly Regex Clock = new(@"^\d{1,2}[:.]\d{2}$");
    static readonly Regex Day = new(@"^(dün|Dün|gestern|Gestern|yesterday|Yesterday|\d{1,2}[./]\d{1,2}[./]\d{2,4}|[A-Za-zÇĞİÖŞÜçğıöşüÄäÖöÜüß]{2,11})$");

    static readonly System.Windows.Automation.Condition RowLike = new AndCondition(new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TreeItem)), NotOffscreen);

    /// <summary>Son liste okumasının özeti (sınama ve "Okuma tanısı").</summary>
    public static string LastListTrace { get; private set; } = "";

    /// <summary>
    /// Sohbet listesinin ekranda görünen satırları (yalnız açık hesabın listesi): numara, satır çerçevesi (ekran pikseli) ve
    /// son mesaj saati/günü. Mesaj önizlemesi okunmaz. Liste: sayfanın sol %45'indeki en uzun tablo; bulunamazsa sol
    /// taraftaki satır biçimli öğeler (satır yüksekliğinde veri/liste öğeleri).
    /// </summary>
    public static (Rect Window, List<ChatListRow> Rows)? ListRows(IntPtr hwnd)
    {
        var watch = Stopwatch.StartNew();
        LastListTrace = "";
        try
        {
            var root = AutomationElement.FromHandle(ChatContentWindow.For(hwnd));
            var window = root.Current.BoundingRectangle;
            if (window.IsEmpty || window.Width < 300) return null;
            var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
            var app = ChatApp(hwnd);
            if (app?.App == "Telegram") return (window, TelegramDesktopRows(hwnd, app.Value.Process, window, scale));
            var note = new StringBuilder();
            var scope = ResolvePage(hwnd, root, window, scale, note, out var undecided);
            if (scope is null && undecided)
            {
                // Gizli hesabın satırları açık hesabın üstüne işaretlenmesin: emin olunana dek işaret yok.
                LastListTrace = note + "açık hesap kesin değil, liste okunmadı";
                return (window, []);
            }
            if (scope is not null && ReadTelegramWeb(scope, new StringBuilder(), withProfile: false) is not null)
                return (window, TelegramWebRows(scope, app?.Process ?? "", Native.WindowTitle(hwnd), scale));
            return ReadListRows(root, window, scale, scope?.Doc, scope?.Shared == true, note + (scope is null ? "" : $"sayfa: {scope.How} · "));
        }
        catch (Exception e)
        {
            LastListTrace = $"liste okunamadı ({e.GetType().Name})";
            throw;
        }
        finally { LastListTrace = $"{watch.ElapsedMilliseconds} ms · {LastListTrace}"; }
    }

    static List<ChatListRow> FastListRows(Rect page, double scale)
    {
        var rows = new List<ChatListRow>();
        var seen = new HashSet<(string Phone, int Y)>();
        // Satır başlığı (numara) avatarın sağında: sol menü + avatar ≈ 150–190 px; liste sütunu sayfanın en çok %40'ı.
        var x = Math.Min(page.X + 175 * scale, page.X + page.Width * 0.3);
        var y = page.Y + 96 * scale;
        var guard = 0;
        while (y < page.Bottom - 10 * scale && rows.Count < 30 && guard++ < 80)
        {
            var chain = Chain(new Point(x, y), 10);
            bool RowLike((Rect Frame, string Text, ControlType Type, AutomationElement Element) c) =>
                (c.Type == ControlType.DataItem || c.Type == ControlType.ListItem || c.Type == ControlType.TreeItem)
                && c.Frame.Height >= 40 * scale && c.Frame.Height <= 130 * scale && c.Frame.Width > 150 * scale;
            var rowIndex = chain.FindLastIndex(c => RowLike(c));
            if (rowIndex < 0) { y += 24 * scale; continue; }
            var row = chain[rowIndex];
            string? phone = null, time = null;
            // Dıştan içe: satırın (ve hücrenin) içerikten oluşan adı; o da yoksa noktadaki metin.
            for (var i = rowIndex; i >= 0 && phone is null; i--)
            {
                if (RowLike(chain[i])) (phone, time) = RowFromName(chain[i].Text);
                else if (chain[i].Type == ControlType.Text) phone = PaydaPhone.Detect(ChatHeader.Subject(chain[i].Text));
            }
            if (phone is not null && seen.Add((phone, (int)row.Frame.Y)))
            {
                // Etiket konumu için ek ölçümü yalnız işaret çizilecek satırlarda yap.
                double? titleRight = null;
                var titleChain = y >= row.Frame.Y + row.Frame.Height * 0.15 && y <= row.Frame.Y + row.Frame.Height * 0.5
                    ? chain : Chain(new Point(x, row.Frame.Y + row.Frame.Height * 0.32), 3);
                foreach (var c in titleChain)
                    if (c.Type == ControlType.Text && c.Frame.Width > 0 && c.Frame.Y >= row.Frame.Y && c.Frame.Bottom <= row.Frame.Y + row.Frame.Height * 0.62)
                    { titleRight = c.Frame.Right; break; }
                rows.Add(new ChatListRow(phone, row.Frame, time, titleRight));
            }
            // Sonraki satırın numara satırına denk gel (satırlar eşit yükseklikte).
            y = Math.Max(y + 24 * scale, row.Frame.Bottom + row.Frame.Height * 0.32);
        }
        return rows;
    }

    static readonly Regex TimeTokens = new(@"\d{1,2}[:.]\d{2}(?:[:.]\d{2,4})?|\d{1,2}/\d{1,2}/\d{2,4}");
    static readonly Regex LeadingGroup = new(@"^\s*(\+?\d[\d \u00A0().\-]{6,20}\d)");

    /// <summary>
    /// Sohbet satırının adından numara ve saat/gün ("‪+41 79 666 40 13‬ 14:02 oke" → +41796664013, "14:02"). WhatsApp numarayı
    /// yön işaretleri (U+202A…U+202C) arasına koyar; yoksa saat/tarih numaraya EKLENMESİN diye önce onlar ayrılır.
    /// Önizleme metni kullanılmaz.
    /// </summary>
    /// <summary>
    /// Aday satır başka (daha uzun) bir adayın içinde mi (iç içe öğe)? Öyleyse ayrı satır değildir.
    /// </summary>
    public static bool IsNestedRow(Rect frame, IReadOnlyList<Rect> all, double scale)
    {
        var tolerance = 3 * scale;
        foreach (var other in all)
        {
            if (other == frame || other.Height <= frame.Height + tolerance) continue;
            if (frame.Left >= other.Left - tolerance && frame.Right <= other.Right + tolerance
                && frame.Top >= other.Top - tolerance && frame.Bottom <= other.Bottom + tolerance) return true;
        }
        // Kısa olmak tek başına yeterli değil: listenin kenarında yarısı görünen gerçek satır da kısadır.
        return false;
    }

    public static (string? Phone, string? Time) RowFromName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (null, null);
        string? phone = null;
        string rest;
        var lre = raw.IndexOf('\u202A');
        var pdf = lre >= 0 ? raw.IndexOf('\u202C', lre + 1) : -1;
        if (lre >= 0 && lre < 4 && pdf > lre)
        {
            phone = PaydaPhone.Detect(raw[(lre + 1)..pdf]);
            rest = ChatHeader.Subject(raw[(pdf + 1)..]);
        }
        else rest = "";
        if (phone is null)
        {
            var cleaned = new string(raw.Where(c => !"\u200E\u200F\u202A\u202B\u202C\u2066\u2067\u2068\u2069".Contains(c)).ToArray());
            var masked = TimeTokens.Replace(cleaned, m => new string('|', m.Length));
            var match = LeadingGroup.Match(masked);
            if (match.Success && PaydaPhone.Detect(match.Groups[1].Value) is { } found)
            {
                phone = found;
                rest = cleaned[(match.Groups[1].Index + match.Groups[1].Length)..];
            }
        }
        if (phone is null) return (null, null);
        var first = rest.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var time = first is not null && (Clock.IsMatch(first) || TimeTokens.IsMatch(first) && first.Length <= 10 || Day.IsMatch(first)) ? first : null;
        return (phone, time);
    }

    static (Rect Window, List<ChatListRow> Rows)? ReadListRows(AutomationElement root, Rect window, double scale, AutomationElement? active,
        bool shared, string prefix)
    {
        var scope = active ?? root;
        Rect page;
        try { page = active?.Current.BoundingRectangle ?? window; } catch { page = window; }
        var trace = new StringBuilder(prefix + (active is null ? "görünüm yok · " : "görünüm var · "));
        bool LeftSide(Rect f) => f.Left >= page.Left - 8 * scale && f.Right <= page.Left + page.Width * 0.60
            && f.Left + f.Width / 2 <= page.Left + page.Width * 0.45;

        AutomationElementCollection tables;
        using (Cache().Activate()) tables = scope.FindAll(TreeScope.Descendants, Tables);
        var table = tables.Cast<AutomationElement>()
            .Select(element => (Element: element, Info: Info(element)))
            .Where(candidate => candidate.Info is { } info && !info.Frame.IsEmpty
                && LeftSide(info.Frame) && info.Frame.IntersectsWith(page))
            .OrderByDescending(candidate => Rect.Intersect(candidate.Info!.Value.Frame, page).Height)
            .FirstOrDefault();
        trace.Append($"tablo adayı {tables.Count}, seçilen {(table.Info is { } ti ? TypeName(ti.Type) : "yok")} · ");

        List<ChatListRow> rows = table.Element is null ? [] : ReadRowsIn(table.Element, Rect.Intersect(table.Info!.Value.Frame, page), true);
        if (rows.Count == 0) rows = ReadRowsIn(scope, page, false);
        if (rows.Count == 0 && active is not null && !shared)
        {
            rows = FastListRows(page, scale);
            trace.Append("nokta taraması · ");
        }

        List<ChatListRow> ReadRowsIn(AutomationElement container, Rect viewport, bool insideTable)
        {
            // Chromium satırları bir rowgroup altında sunabilir. UIA, satır ve hücre için aynı
            // kontrol türünü de kullanabilir; aynı konumdaki dış öğeyi seç.
            AutomationElementCollection items;
            using (Cache().Activate()) items = container.FindAll(TreeScope.Descendants, RowLike);
            var candidates = new List<(AutomationElement Element, Rect Frame, string Name)>();
            foreach (AutomationElement item in items)
            {
                if (Info(item) is not { } info || info.Frame.IsEmpty) continue;
                var f = info.Frame;
                if (!f.IntersectsWith(viewport) || !LeftSide(f) || f.Width < 90 * scale) continue;
                // Yapısal tablo sınırı varken tarayıcı yakınlaştırmasına bağlı satır yüksekliğini dayatma.
                if (!insideTable && (f.Height < 24 * scale || f.Height > 160 * scale)) continue;
                var same = candidates.FindIndex(r => Math.Abs(r.Frame.Top - f.Top) < 3 * scale);
                if (same < 0) candidates.Add((item, f, info.Text));
                else if (f.Width > candidates[same].Frame.Width) candidates[same] = (item, f, info.Text);
            }

            // ÇİFT ETİKET HATASI: Chromium satırın İÇİNDEKİ parçaları da (başlık şeridi vb.) aynı türle verebilir; bunlar ayrı
            // satır sayılınca aynı numaraya ikinci şerit + etiket çiziliyordu ("yazılar çift"). Başka bir adayın içinde kalan
            // adaylar atılır.
            var frames = candidates.Select(c => c.Frame).ToList();
            candidates = candidates.Where(c => !IsNestedRow(c.Frame, frames, scale)).ToList();
            trace.Append($"satır adayı {candidates.Count} · ");
            var result = new List<ChatListRow>();
            foreach (var (row, frame, name) in candidates.OrderBy(candidate => candidate.Frame.Top))
            {
                var (phone, time) = RowFromName(name);
                if (phone is null || time is null)
                {
                    AutomationElementCollection texts;
                    using (Cache().Activate()) texts = row.FindAll(TreeScope.Descendants, Texts);
                    var titleRead = phone is not null;
                    var orderedTexts = texts.Cast<AutomationElement>().Select(Info)
                        .OfType<(Rect Frame, string Text, ControlType Type)>()
                        .OrderBy(text => text.Frame.Top);
                    foreach (var t in orderedTexts)
                    {
                        if (t.Frame.IsEmpty || t.Text.Length == 0) continue;
                        if (t.Frame.Top >= frame.Top + frame.Height * 0.55) continue;
                        var subject = ChatHeader.Subject(t.Text);
                        if (t.Frame.Right > frame.Left + frame.Width * 0.82 && (Clock.IsMatch(subject) || Day.IsMatch(subject)))
                            time ??= subject;
                        else if (!titleRead && t.Frame.Left < frame.Left + frame.Width * 0.7)
                        {
                            phone = PaydaPhone.Detect(subject);
                            titleRead = true;
                        }
                        if (titleRead && time is not null) break;
                    }
                }
                if (phone is null) continue;
                var visible = Rect.Intersect(frame, viewport);
                // Başlık görünür alanın dışındaysa etiket üst menüye veya sonraki satıra taşmasın.
                if (visible.Height >= 20 * scale && frame.Top >= viewport.Top - 2 * scale)
                    result.Add(new ChatListRow(phone, visible, time));
            }
            return result;
        }

        trace.Append($"numaralı {rows.Count}");
        LastListTrace = trace.ToString();
        return (window, rows);
    }

    static string Mask(string? phone) => phone is null ? "yok" : phone.Length <= 2 ? "…" : "…" + phone[^2..];
}

/// <summary>
/// Okuyucuları HEMEN uyandıran sinyal (Mac'teki "uygulama etkinleşti" bildiriminin karşılığı): ön pencere ya da klavye odağı
/// değişince (sohbete tıklama, hesap değiştirme) başlık ve liste o an okunur; arada kısa aralıklı yoklama sürer.
/// </summary>
public static class ChatSignals
{
    public static readonly AutoResetEvent Header = new(false);
    public static readonly AutoResetEvent List = new(false);
    static int revision, listRevision;
    public static int Revision => Volatile.Read(ref revision);
    public static int ListRevision => Volatile.Read(ref listRevision);
    static Native.WinEventProc? proc;
    static readonly List<IntPtr> hooks = [];

    public static void WakeList()
    {
        Interlocked.Increment(ref listRevision);
        List.Set();
    }

    /// <summary>Arayüz iş parçacığından (ileti döngüsü olan) bir kez çağrılır.</summary>
    public static void Install()
    {
        if (proc is not null) return;
        proc = (_, kind, hwnd, objectId, childId, _, _) =>
        {
            var foreground = Native.GetForegroundWindow();
            const uint root = 2; // GA_ROOT
            if (hwnd == IntPtr.Zero) return;
            // WhatsApp masaüstü: odak olayları WebView2'nin kendi penceresinden gelir (uygulama penceresinin altı değil).
            var content = ChatContentWindow.LastHost == foreground ? ChatContentWindow.LastContent : IntPtr.Zero;
            var ofForeground = hwnd == foreground || Native.GetAncestor(hwnd, root) == foreground;
            var ofContent = content != IntPtr.Zero && (hwnd == content || Native.GetAncestor(hwnd, root) == content);
            if (!ofForeground && !ofContent) return;
            if (kind is Native.EVENT_OBJECT_LOCATIONCHANGE or Native.EVENT_OBJECT_NAMECHANGE)
            {
                // Mesaj balonlarının olaylarını değil, yalnız ana pencerenin boyut ve başlık değişimini kullan.
                if (hwnd != foreground || objectId != 0 || childId != 0) return;
            }
            if (kind != Native.EVENT_SYSTEM_SCROLLINGEND)
            {
                Interlocked.Increment(ref revision);
                Header.Set();
            }
            WakeList();
        };
        foreach (var kind in new[] { Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_OBJECT_FOCUS,
                     Native.EVENT_SYSTEM_SCROLLINGEND, Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_NAMECHANGE })
        {
            var hook = Native.SetWinEventHook(kind, kind, IntPtr.Zero, proc, 0, 0,
                Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
            if (hook != IntPtr.Zero) hooks.Add(hook);
        }
    }

    public static void Uninstall()
    {
        foreach (var hook in hooks) Native.UnhookWinEvent(hook);
        hooks.Clear();
        proc = null;
        Header.Set();
        List.Set();
    }
}
