using System.Diagnostics;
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

/// <summary>
/// Sohbet uygulamasının UI Automation ağacından YALNIZ başlık şeridindeki numarayı okur (Mac'teki erişilebilirlik okumasının
/// Windows karşılığı). Mesaj içeriği okunmaz; soldaki sohbet listesi (başka kişilerin numaraları) dışarıda bırakılır.
/// </summary>
public static class ChatReader
{
    static readonly Dictionary<string, string> ChatApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WhatsApp"] = "WhatsApp", ["WhatsApp.Root"] = "WhatsApp", ["WhatsAppDesktop"] = "WhatsApp",
        ["Ferdium"] = "Ferdium", ["CokluWhatsApp"] = "Çoklu WhatsApp", ["Telegram"] = "Telegram",
    };
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi" };

    /// <summary>Sınamada kendi sahte sohbet penceremiz de sohbet sayılır.</summary>
    public static Func<string, string, bool>? ExtraChatWindow { get; set; }

    public static (string Process, string App)? ChatApp(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        string name;
        try { name = Process.GetProcessById((int)Native.ProcessId(hwnd)).ProcessName; } catch { return null; }
        var title = Native.WindowTitle(hwnd);
        if (ChatApps.TryGetValue(name, out var app)) return (name, app);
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

    /// <summary>
    /// Sağ bölmenin üst şeridi (pencerenin sol %32'si sohbet listesi sayılır; üstten 150 pt). Numara bulunursa numara;
    /// yoksa "Ad, durum" biçimli başlık düğmesinden kişi adı. Etkin görünüm bulunamazsa ve şeritte birden çok FARKLI
    /// numara varsa hiçbirini almaz (yanlış kişi yerine boş).
    /// </summary>
    public static (string? Phone, string? Name) ReadHeader(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        var window = root.Current.BoundingRectangle;
        if (window.IsEmpty || window.Width < 200) return (null, null);
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        var band = new Rect(window.X + window.Width * 0.32, window.Y, window.Width * 0.68, 150 * scale);
        var active = ActiveDocument(root, window);

        var cache = new CacheRequest { TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        AutomationElementCollection found;
        using (cache.Activate()) found = (active ?? root).FindAll(TreeScope.Descendants, Candidates);

        string? name = null;
        var phones = new List<string>();
        foreach (AutomationElement element in found)
        {
            Rect frame;
            string text;
            ControlType type;
            try
            {
                frame = (Rect)element.GetCachedPropertyValue(AutomationElement.BoundingRectangleProperty);
                text = element.Cached.Name ?? "";
                type = element.Cached.ControlType;
            }
            catch { continue; }
            if (text.Length == 0 || frame.IsEmpty || !band.Contains(new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2))) continue;
            var subject = ChatHeader.Subject(text);
            var phone = PaydaPhone.Detect(subject);
            if (phone is not null)
            {
                if (active is not null) return (phone, null);
                if (!phones.Contains(phone)) phones.Add(phone);
                continue;
            }
            if (name is null && type == ControlType.Button && text.Contains(',') && subject.Length is > 0 and <= 60) name = subject;
        }
        return phones.Count == 1 ? (phones[0], null) : (null, phones.Count == 0 ? name : null);
    }

    /// <summary>
    /// Ferdium gibi çok hesaplı uygulamalarda GİZLİ hesapların görünümleri de ağaçta durur. Açık hesap, klavye odağının
    /// (sohbet yazı kutusu) bulunduğu büyük web belgesidir; yoksa sohbet bölmesinde ekranda görünen noktanın belgesi.
    /// </summary>
    static AutomationElement? ActiveDocument(AutomationElement root, Rect window)
    {
        AutomationElement? BigDocument(AutomationElement? start)
        {
            var walker = TreeWalker.ControlViewWalker;
            var node = start;
            for (var i = 0; i < 80 && node is not null; i++)
            {
                try
                {
                    if (node.Current.ControlType == ControlType.Document && node.Current.BoundingRectangle.Width > window.Width * 0.5) return node;
                    if (Automation.Compare(node, root)) return null;
                    node = walker.GetParent(node);
                }
                catch { return null; }
            }
            return null;
        }

        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused is not null && focused.Current.ProcessId == root.Current.ProcessId && BigDocument(focused) is { } fromFocus) return fromFocus;
        }
        catch { }
        foreach (var (fx, fy) in new[] { (0.66, 0.5), (0.66, 0.3), (0.5, 0.75) })
        {
            try
            {
                var hit = AutomationElement.FromPoint(new Point(window.X + window.Width * fx, window.Y + window.Height * fy));
                if (hit.Current.ProcessId == root.Current.ProcessId && BigDocument(hit) is { } fromHit) return fromHit;
            }
            catch { }
        }
        return null;
    }
}
