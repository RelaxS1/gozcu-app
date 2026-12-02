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
    /// <summary>Kayıtlı kişi için hatırlanan numaranın anahtarı.</summary>
    public string? NameKey => ChatName is null ? null : $"{ProcessName}|{ChatName}";
    /// <summary>Sohbet ipuçlarının bağlandığı anahtar: numara, yoksa kişi adı, yoksa pencere.</summary>
    public string ConversationKey => Phone ?? NameKey ?? $"{ProcessName}|{WindowTitle}";

    /// <summary>Hesap eşlemesi anahtarı. Ferdium başlığı "Ferdium - &lt;servis&gt; - …" → servis adı (açık WhatsApp hesabı).</summary>
    public string AccountKey
    {
        get
        {
            var parts = WindowTitle.Split(" - ").Select(p => p.Trim()).ToArray();
            if (ProcessName.Equals("ferdium", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2 && parts[0] == "Ferdium") return parts[1];
            return "";
        }
    }

    public string MapKey => $"{ProcessName.ToLowerInvariant()}|{AccountKey}";

    public bool SameChat(ChatIdentity? other) => other is not null && other.Hwnd == Hwnd && other.Phone == Phone
        && other.ChatName == ChatName && other.WindowTitle == WindowTitle;
}

/// <summary>Sohbet listesinde ekranda görünen bir satır (ekran pikseli).</summary>
public sealed record ChatListRow(string Phone, Rect Frame, string? Time);

/// <summary>
/// Sohbet uygulamasının UI Automation ağacından YALNIZ başlık şeridindeki numarayı ve listedeki satır numaralarını okur
/// (Mac'teki erişilebilirlik okumasının Windows karşılığı). Mesaj içeriği okunmaz.
///
/// WhatsApp (Windows uygulaması WebView2), Ferdium ve tarayıcıdaki WhatsApp Web aynı sayfadır: başlık, açık sohbetin
/// (yazı kutusunun bulunduğu sağ sütunun) EN ÜSTÜNDEKİ şerittir; sohbet listesi sol sütundaki tablodur.
/// </summary>
public static class ChatReader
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
        try { name = Process.GetProcessById((int)Native.ProcessId(hwnd)).ProcessName; } catch { return null; }
        var title = Native.WindowTitle(hwnd);
        if (ChatApps.TryGetValue(name, out var app)) return (name, app);
        if (name.StartsWith("WhatsApp", StringComparison.OrdinalIgnoreCase)) return (name, "WhatsApp");
        if (Browsers.Contains(name) && title.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) return (name, "WhatsApp Web");
        if (ExtraChatWindow?.Invoke(name, title) == true) return (name, "Sınama");
        return null;
    }

    public static ChatIdentity? Read(IntPtr hwnd)
    {
        var app = ChatApp(hwnd);
        if (app is null) return null;
        var title = Native.WindowTitle(hwnd);
        (string? Phone, string? Name) header = (null, null);
        try { header = ReadHeader(hwnd); }
        catch (Exception e) { Log.Write("başlık okunamadı: " + e.GetType().Name); }
        return new ChatIdentity(app.Value.Process, app.Value.App, title, hwnd, header.Phone, header.Phone is null ? header.Name : null);
    }

    static readonly PropertyCondition NotOffscreen = new(AutomationElement.IsOffscreenProperty, false);
    static readonly System.Windows.Automation.Condition Candidates = new AndCondition(NotOffscreen, new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group)));
    static readonly System.Windows.Automation.Condition EditBoxes = new AndCondition(NotOffscreen,
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
    static readonly System.Windows.Automation.Condition Tables = new AndCondition(NotOffscreen, new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataGrid),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Table),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.List)));
    static readonly System.Windows.Automation.Condition Texts = new AndCondition(NotOffscreen,
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));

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
    public static (string? Phone, string? Name) ReadHeader(IntPtr hwnd)
    {
        var trace = new StringBuilder();
        var result = ReadHeaderCore(hwnd, trace);
        LastTrace = $"{DateTime.Now:HH:mm:ss} · {trace}→ numara {Mask(result.Phone)}, ad {(result.Name is null ? "yok" : "var")}";
        return result;
    }

    static (string? Phone, string? Name) ReadHeaderCore(IntPtr hwnd, StringBuilder trace)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var window = root.Current.BoundingRectangle;
        if (window.IsEmpty || window.Width < 200) { trace.Append("pencere küçük "); return (null, null); }
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        var active = ActiveDocument(root, window);
        Rect band;
        if (active is { } doc)
        {
            var page = doc.Current.BoundingRectangle;
            var left = page.X + page.Width * 0.30;
            var composer = Composer(doc, page);
            if (composer is { } box) left = Math.Max(page.X + page.Width * 0.22, box.X - 140 * scale);
            band = new Rect(left, page.Y, Math.Max(10, page.Right - left), 90 * scale);
            trace.Append($"açık görünüm var · yazı kutusu {(composer is null ? "yok" : "var")} · ");
        }
        else
        {
            band = new Rect(window.X + window.Width * 0.32, window.Y, window.Width * 0.68, 130 * scale);
            trace.Append("açık görünüm YOK (pencere şeridi) · ");
        }

        AutomationElementCollection found;
        using (Cache().Activate()) found = (active ?? root).FindAll(TreeScope.Descendants, Candidates);

        string? buttonName = null, firstText = null;
        var phones = new List<string>();
        var inBand = 0;
        foreach (AutomationElement element in found)
        {
            if (Info(element) is not { } info || info.Text.Length == 0 || !Inside(band, info.Frame)) continue;
            inBand++;
            var subject = ChatHeader.Subject(info.Text);
            var phone = PaydaPhone.Detect(subject);
            if (phone is not null)
            {
                if (active is not null) { trace.Append($"şeritte {inBand}. öğe numara "); return (phone, null); }
                if (!phones.Contains(phone)) phones.Add(phone);
                continue;
            }
            if (buttonName is null && info.Type == ControlType.Button && info.Text.Contains(',') && subject.Length is > 0 and <= 60) buttonName = subject;
            if (firstText is null && info.Type == ControlType.Text && LooksLikeName(subject)) firstText = subject;
        }
        trace.Append($"şeritte {inBand} öğe, {phones.Count} farklı numara ");
        // Açık görünüm yoksa (ör. Ferdium'da gizli hesap görünümleri karışabilir) yalnız TEK numara güvenilir.
        if (phones.Count == 1) return (phones[0], null);
        if (phones.Count > 1) return (null, null);
        return (null, buttonName ?? (active is not null ? firstText : null));
    }

    static readonly Regex StatusWords = new(@"^(çevrimiçi|online|yazıyor|schreibt|typing|son görülme|zuletzt|last seen|kişi bilgisi|profil)", RegexOptions.IgnoreCase);

    static bool LooksLikeName(string text) => text.Length is > 0 and <= 60 && !StatusWords.IsMatch(text) && !text.All(c => char.IsDigit(c) || char.IsPunctuation(c) || char.IsWhiteSpace(c));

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

    /// <summary>
    /// Açık sayfa (web belgesi). Ferdium gibi çok hesaplı uygulamalarda GİZLİ hesapların görünümleri de ağaçta durur: açık
    /// hesap, klavye odağının (sohbet yazı kutusu) bulunduğu büyük belgedir; yoksa sohbet bölmesinde ekranda görünen noktanın
    /// belgesi. WhatsApp'ın Windows uygulamasında içerik AYRI süreçte (WebView2) çizilir: süreç kimliği değil, belgenin bu
    /// pencerenin içinde olması (yukarı yürüyünce bu pencereye varılması) aranır.
    /// </summary>
    public static AutomationElement? ActiveDocument(AutomationElement root, Rect window)
    {
        AutomationElement? BigDocument(AutomationElement? start)
        {
            var walker = TreeWalker.ControlViewWalker;
            var node = start;
            AutomationElement? doc = null;
            for (var i = 0; i < 120 && node is not null; i++)
            {
                try
                {
                    if (Automation.Compare(node, root)) return doc;
                    if (doc is null && node.Current.ControlType == ControlType.Document && node.Current.BoundingRectangle.Width > window.Width * 0.5) doc = node;
                    node = walker.GetParent(node);
                }
                catch { return null; }
            }
            return null;
        }

        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null && BigDocument(focused) is { } fromFocus) return fromFocus;
        }
        catch { }
        foreach (var (fx, fy) in new[] { (0.66, 0.5), (0.66, 0.3), (0.5, 0.75) })
        {
            try
            {
                var hit = AutomationElement.FromPoint(new Point(window.X + window.Width * fx, window.Y + window.Height * fy));
                if (BigDocument(hit) is { } fromHit) return fromHit;
            }
            catch { }
        }
        return null;
    }

    static readonly Regex Clock = new(@"^\d{1,2}[:.]\d{2}$");
    static readonly Regex Day = new(@"^(dün|Dün|gestern|Gestern|yesterday|Yesterday|\d{1,2}[./]\d{1,2}[./]\d{2,4}|[A-Za-zÇĞİÖŞÜçğıöşüÄäÖöÜüß]{2,11})$");

    /// <summary>
    /// Sohbet listesinin ekranda görünen satırları (yalnız açık hesabın listesi): numara, satır çerçevesi (ekran pikseli) ve
    /// son mesaj saati/günü. Mesaj önizlemesi okunmaz. Liste: sayfanın sol %45'indeki en uzun tablo.
    /// </summary>
    public static (Rect Window, List<ChatListRow> Rows)? ListRows(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var window = root.Current.BoundingRectangle;
        if (window.IsEmpty || window.Width < 300) return null;
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        var scope = ActiveDocument(root, window) ?? root;
        var page = scope.Current.BoundingRectangle;
        AutomationElementCollection tables;
        using (Cache().Activate()) tables = scope.FindAll(TreeScope.Descendants, Tables);
        AutomationElement? table = null;
        var tallest = 200 * scale;
        foreach (AutomationElement candidate in tables)
        {
            if (Info(candidate) is not { } info || info.Frame.IsEmpty) continue;
            if (info.Frame.X + info.Frame.Width / 2 > page.X + page.Width * 0.45 || info.Frame.Height <= tallest) continue;
            table = candidate;
            tallest = info.Frame.Height;
        }
        var rows = new List<ChatListRow>();
        if (table is null) return (window, rows);
        AutomationElementCollection children;
        using (Cache().Activate()) children = table.FindAll(TreeScope.Children, NotOffscreen);
        var seen = new HashSet<string>();
        foreach (AutomationElement row in children)
        {
            if (Info(row) is not { } rowInfo) continue;
            var f = rowInfo.Frame;
            if (f.IsEmpty || f.Height < 36 * scale || f.Height > 130 * scale || f.Bottom < window.Y + 60 * scale || f.Y > window.Bottom - 8) continue;
            AutomationElementCollection texts;
            using (Cache().Activate()) texts = row.FindAll(TreeScope.Descendants, Texts);
            string? phone = null, time = null;
            foreach (AutomationElement text in texts)
            {
                if (Info(text) is not { } t || t.Text.Length == 0) continue;
                var subject = ChatHeader.Subject(t.Text);
                if (phone is null && PaydaPhone.Detect(subject) is { } found) { phone = found; continue; }
                if (time is null && Clock.IsMatch(subject)) time = subject;
                else if (time is null && subject.Length <= 12 && Day.IsMatch(subject) && t.Frame.X > f.X + f.Width * 0.7) time = subject;
            }
            if (phone is not null && seen.Add($"{phone}|{(int)f.Y}")) rows.Add(new ChatListRow(phone, f, time));
        }
        return (window, rows);
    }

    static string Mask(string? phone) => phone is null ? "yok" : phone.Length <= 2 ? "…" : "…" + phone[^2..];
}
