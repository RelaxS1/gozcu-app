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
            // WhatsApp başlığı 59–64 px: 72 px şerit başlığı alır, altındaki ilk mesaj balonunu (merkezi daha aşağıda) almaz.
            band = new Rect(left, page.Y, Math.Max(10, page.Right - left), 72 * scale);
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
        var wideWidth = 0.0;
        var phones = new List<string>();
        var inBand = 0;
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
                if (active is not null) { trace.Append($"şeritte {inBand}. öğe numara ({TypeName(info.Type)}) "); return (phone, null); }
                if (!phones.Contains(phone)) phones.Add(phone);
                continue;
            }
            if (info.Type == ControlType.Button)
            {
                if (commaName is null && info.Text.Contains(',') && subject.Length is > 0 and <= 60) commaName = subject;
                if (info.Frame.Width > wideWidth) { wideWidth = info.Frame.Width; wideButton = WithoutStatus(subject); }
            }
            if (firstText is null && info.Type == ControlType.Text && LooksLikeName(subject)) firstText = subject;
        }
        trace.Append($"şeritte {inBand} öğe, {phones.Count} farklı numara ");
        // Açık görünüm yoksa (ör. Ferdium'da gizli hesap görünümleri karışabilir) yalnız TEK numara güvenilir.
        if (phones.Count == 1) return (phones[0], null);
        if (phones.Count > 1) return (null, null);
        if (active is null) return (null, commaName);
        // Kayıtlı kişi: başlıktaki ad. Ayrı metinse o; değilse en geniş başlık düğmesinin adı (durum yazısı atılarak).
        var name = commaName ?? firstText ?? (wideButton is { Length: > 0 } w && LooksLikeName(w) ? w : null);
        return (null, name);
    }

    static string TypeName(ControlType type) => type.ProgrammaticName.Replace("ControlType.", "");

    static readonly Regex Leading = new(@"^\+?\d[\d \u00A0().\-]{6,20}\d");

    /// <summary>Metnin BAŞINDAKİ numara ("+41 79 841 79 53 çevrimiçi" → +41798417953).</summary>
    public static string? LeadingPhone(string text)
    {
        var m = Leading.Match(text.Trim());
        return m.Success ? PaydaPhone.Detect(m.Value) : null;
    }

    static readonly Regex Status = new(@"\s+(çevrimiçi|son görülme.*|yazıyor.*|ses kaydediyor.*|online|zuletzt.*|schreibt.*|tippt.*|last seen.*|typing.*|recording.*|kişi bilgisi.*|grup bilgisi.*|click here.*|buraya tıklayın.*)$", RegexOptions.IgnoreCase);

    /// <summary>Başlık düğmesinin adından durum yazısını atar ("Anna Müller son görülme bugün 14:02" → "Anna Müller").</summary>
    public static string WithoutStatus(string text) => Status.Replace(text.Trim(), "").Trim();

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

    static readonly System.Windows.Automation.Condition RowLike = new AndCondition(NotOffscreen, new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TreeItem)));

    /// <summary>Son liste okumasının özeti (sınama ve "Okuma tanısı").</summary>
    public static string LastListTrace { get; private set; } = "";

    /// <summary>
    /// Sohbet listesinin ekranda görünen satırları (yalnız açık hesabın listesi): numara, satır çerçevesi (ekran pikseli) ve
    /// son mesaj saati/günü. Mesaj önizlemesi okunmaz. Liste: sayfanın sol %45'indeki en uzun tablo; bulunamazsa sol
    /// taraftaki satır biçimli öğeler (satır yüksekliğinde veri/liste öğeleri).
    /// </summary>
    public static (Rect Window, List<ChatListRow> Rows)? ListRows(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var window = root.Current.BoundingRectangle;
        if (window.IsEmpty || window.Width < 300) return null;
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        var active = ActiveDocument(root, window);
        var scope = active ?? root;
        var page = scope.Current.BoundingRectangle;
        var trace = new StringBuilder(active is null ? "görünüm yok · " : "görünüm var · ");
        bool LeftSide(Rect f) => f.X + f.Width / 2 <= page.X + page.Width * 0.45;
        bool RowSized(Rect f) => !f.IsEmpty && f.Height >= 36 * scale && f.Height <= 130 * scale && f.Bottom > window.Y + 60 * scale && f.Y < window.Bottom - 8;

        AutomationElementCollection tables;
        using (Cache().Activate()) tables = scope.FindAll(TreeScope.Descendants, Tables);
        AutomationElement? table = null;
        var tallest = 200 * scale;
        foreach (AutomationElement candidate in tables)
        {
            if (Info(candidate) is not { } info || info.Frame.IsEmpty || !LeftSide(info.Frame) || info.Frame.Height <= tallest) continue;
            table = candidate;
            tallest = info.Frame.Height;
        }
        trace.Append($"tablo adayı {tables.Count}, seçilen {(table is null ? "yok" : TypeName(Info(table)!.Value.Type))} · ");

        var rowElements = new List<(AutomationElement Element, Rect Frame, string Name)>();
        if (table is not null)
        {
            AutomationElementCollection children;
            using (Cache().Activate()) children = table.FindAll(TreeScope.Children, NotOffscreen);
            foreach (AutomationElement row in children)
                if (Info(row) is { } ri && RowSized(ri.Frame)) rowElements.Add((row, ri.Frame, ri.Text));
        }
        if (rowElements.Count == 0)
        {
            // Yedek: soldaki satır biçimli öğeler; iç içe olanlardan (satır > hücre) her yükseklik için en genişi.
            AutomationElementCollection items;
            using (Cache().Activate()) items = scope.FindAll(TreeScope.Descendants, RowLike);
            foreach (AutomationElement item in items)
            {
                if (Info(item) is not { } ii || !RowSized(ii.Frame) || !LeftSide(ii.Frame)) continue;
                var same = rowElements.FindIndex(r => Math.Abs(r.Frame.Y - ii.Frame.Y) < 8 * scale);
                if (same < 0) rowElements.Add((item, ii.Frame, ii.Text));
                else if (ii.Frame.Width > rowElements[same].Frame.Width) rowElements[same] = (item, ii.Frame, ii.Text);
            }
            rowElements.Sort((a, b) => a.Frame.Y.CompareTo(b.Frame.Y));
            trace.Append($"yedek satır {rowElements.Count} · ");
        }
        else trace.Append($"tablo satırı {rowElements.Count} · ");

        var rows = new List<ChatListRow>();
        var seen = new HashSet<string>();
        foreach (var (row, f, rowName) in rowElements)
        {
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
            // Satırın içindekiler ayrı öğe değilse: satır adının başındaki numara.
            phone ??= LeadingPhone(ChatHeader.Subject(rowName));
            if (phone is not null && seen.Add($"{phone}|{(int)f.Y}")) rows.Add(new ChatListRow(phone, f, time));
        }
        trace.Append($"numaralı {rows.Count}");
        LastListTrace = trace.ToString();
        return (window, rows);
    }

    static string Mask(string? phone) => phone is null ? "yok" : phone.Length <= 2 ? "…" : "…" + phone[^2..];
}
