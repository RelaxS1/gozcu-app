using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Telegram Web (Ferdium'daki Telegram servisi ya da tarayıcı): açık kişi sayfanın ADRESİNDEN okunur. Chromium, belgenin UI
/// Automation değeri olarak adresi verir. K sürümünde adres kullanıcı adını taşır; A sürümünde kişi kimliğini — kullanıcı adı o
/// zaman açık profil sütunundaki "@ad · Username" satırından alınır ve kimliğe bağlı hatırlanır.
/// </summary>
public static partial class ChatReader
{
    [ThreadStatic] static TelegramWeb? lastTelegram;
    static readonly object telegramLock = new();
    /// <summary>Sayfa kimliği → Telegram Web mi. Telegram olmayan sayfaya en çok 5 sn'de bir sorulur.</summary>
    static readonly Dictionary<string, (bool Telegram, long At)> telegramPages = new();
    /// <summary>Profil satırı araması pahalıdır: aynı kişi için en çok 2 sn'de bir, yavaş makinede süresinin 20 katı arayla.</summary>
    static (string Peer, long At, string? Username, long Cost) profileScan;

    /// <summary>Son okunan profil kimindi. Kullanıcı adı tektir: başka kimlikte aynı ad görünüyorsa ekrandaki profil öncekinindir.</summary>
    static (string Peer, string Username)? profileOwner;

    static readonly System.Windows.Automation.Condition UsernameRows = new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
    static readonly System.Windows.Automation.Condition UsernameLabel = new OrCondition(
        TelegramWeb.UsernameLabels.Select(l => (System.Windows.Automation.Condition)new PropertyCondition(AutomationElement.NameProperty, l,
            PropertyConditionFlags.IgnoreCase)).ToArray());

    static string? Address(AutomationElement document)
    {
        try { return document.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ? ((ValuePattern)pattern).Current.Value : null; }
        catch { return null; }
    }

    static TelegramWeb? ReadTelegramWeb(PageScope scope, StringBuilder trace, bool withProfile = true)
    {
        var id = IdOf(scope.Doc);
        lock (telegramLock)
            if (id.Length > 0 && telegramPages.TryGetValue(id, out var known) && !known.Telegram && Environment.TickCount64 - known.At < 5_000) return null;
        var url = Address(scope.Doc);
        var web = TelegramWeb.FromUrl(url);
        lock (telegramLock)
        {
            if (telegramPages.Count > 64) telegramPages.Clear();
            telegramPages[id] = (web is not null, Environment.TickCount64);
        }
        if (web is null || !withProfile) return web;
        trace.Append(web.Username is not null ? "Telegram Web adresinde kullanıcı adı · " : web.PeerId is not null ? "Telegram Web kişi kimliği · " : "Telegram Web, sohbet seçili değil · ");
        // K sürümü kullanıcı adı varsa adrese onu yazar: kimlik yazıyorsa ad yoktur, kişi Payda'da kimliğiyle bilinir.
        if (web.PeerId is not { } peer || peer.StartsWith('-')) return web;
        if (TelegramWeb.IsK(url)) return web with { Username = TelegramId.Key(peer) };
        if (ProfileUsername(scope, peer) is not { } username) return web;
        trace.Append("profilde kullanıcı adı · ");
        return new TelegramWeb(username, peer);
    }

    static readonly System.Windows.Automation.Condition Links = new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink), NotOffscreen);

    /// <summary>Sayfa kimliği → sohbet satırlarının kutusu. null: sayfada satır bulunamadı, <c>Until</c>'e dek yeniden aranmaz.</summary>
    static readonly Dictionary<string, (AutomationElement? Box, long Until)> telegramLists = new();

    static CacheRequest LinkCache()
    {
        var cache = Cache();
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(ValuePattern.Pattern);
        cache.Add(ValuePattern.ValueProperty);
        return cache;
    }

    static (string? Url, string? Classes) LinkInfo(AutomationElement link)
    {
        try
        {
            var classes = link.Cached.ClassName;
            return (link.TryGetCachedPattern(ValuePattern.Pattern, out var value) ? ((ValuePattern)value).Cached.Value : null, classes);
        }
        catch (Exception e) when (e is InvalidOperationException or ElementNotAvailableException) { return (null, null); }
    }

    static bool IsChatLink(AutomationElement link) => TelegramWeb.FromUrl(LinkInfo(link).Url)?.PeerId is not null;

    /// <summary>Kutudaki bağlantılar. Kutu sayfanın kendisiyse (liste kabı ağaçta görünmüyor) yalnız doğrudan çocukları: mesajlara inilmez.</summary>
    static List<AutomationElement> LinksIn(AutomationElement box, bool whole = false)
    {
        try
        {
            var page = !whole && box.Current.ControlType == ControlType.Document;
            var cache = LinkCache();
            // Kutu çoğu zaman yalnız ham ağaçta görünen bir kaptır; denetim görünümünde ondan başlayan arama satır atlıyor.
            if (!whole) cache.TreeFilter = Automation.RawViewCondition;
            using (cache.Activate()) return box.FindAll(page ? TreeScope.Children : TreeScope.Descendants, Links).Cast<AutomationElement>().ToList();
        }
        catch { return []; }
    }

    /// <summary>
    /// Sohbet satırları, MESAJLAR TARANMADAN: sayfadaki ilk satır bulunur (liste sayfada mesajlardan önce gelir), satırların
    /// durduğu kutuya çıkılır ve yalnız o kutu okunur. Kutu sayfa başına hatırlanır; boşalınca (klasör değişti) yeniden aranır.
    /// </summary>
    static List<AutomationElement> ChatLinks(PageScope scope, double scale, out string how)
    {
        var id = IdOf(scope.Doc);
        (AutomationElement? Box, long Until) known;
        lock (telegramLock) telegramLists.TryGetValue(id, out known);
        if (known.Box is { } box && LinksIn(box) is { Count: > 0 } remembered) { how = "liste hafızada"; return remembered; }
        how = "liste yok";
        if (known.Box is null && Environment.TickCount64 < known.Until) return [];

        var watch = Stopwatch.StartNew();
        AutomationElement? first;
        using (LinkCache().Activate()) first = scope.Doc.FindFirst(TreeScope.Descendants, Links);
        // Satırlardan önce başka bir bağlantı varsa (duyuru şeridi) ilk sohbet satırı tam aramayla bulunur.
        if (first is not null && !IsChatLink(first)) first = LinksIn(scope.Doc, whole: true).FirstOrDefault(IsChatLink);
        var found = first is null ? null : ListBox(first, scope.Page, scale);
        List<AutomationElement> rows = found is null ? [] : LinksIn(found);
        lock (telegramLock)
        {
            if (telegramLists.Count > 64) telegramLists.Clear();
            // Pahalı ve sonuçsuz arama hemen yinelenmez.
            telegramLists[id] = (rows.Count > 0 ? found : null, Environment.TickCount64 + Math.Clamp(watch.ElapsedMilliseconds * 20, 500, 60_000));
        }
        how = $"liste arandı ({watch.ElapsedMilliseconds} ms)";
        return rows;
    }

    /// <summary>Sınama: liste kutusundan ve sayfanın tamamından bulunan bağlantılar (kimlik@üst kenar) yan yana.</summary>
    internal static string DescribeTelegramList(IntPtr hwnd)
    {
        var root = AutomationElement.FromHandle(ChatContentWindow.For(hwnd));
        var scale = Math.Max(1.0, Native.GetDpiForWindow(hwnd) / 96.0);
        if (ResolvePage(hwnd, root, root.Current.BoundingRectangle, scale, new StringBuilder(), out _) is not { } scope) return "sayfa yok";
        static string Text(List<AutomationElement> links) =>
            string.Join(" ", links.Select(l => $"{TelegramWeb.FromUrl(LinkInfo(l).Url)?.PeerId ?? "?"}@{Info(l)?.Frame.Top:0}"));
        return $"kutu [{Text(ChatLinks(scope, scale, out _))}] · sayfa [{Text(LinksIn(scope.Doc, whole: true))}]";
    }

    /// <summary>Satırların ortak kutusu: ilk satırdan yukarı, liste sütunundan (sayfanın %60'ı) genişe çıkmadan, ilk uzun kaba kadar.</summary>
    static AutomationElement? ListBox(AutomationElement row, Rect page, double scale)
    {
        AutomationElement? box = null;
        var node = row;
        for (var i = 0; i < 6; i++)
        {
            Rect frame;
            try
            {
                node = TreeWalker.RawViewWalker.GetParent(node, DocumentCache);
                if (node is null) break;
                if (node.Cached.ControlType == ControlType.Document) return box ?? node;
                frame = node.Cached.BoundingRectangle;
            }
            catch { break; }
            if (box is not null && frame.Width > page.Width * 0.6) break;
            box = node;
            if (frame.Height >= Math.Min(page.Height * 0.4, 400 * scale)) break;
        }
        return box;
    }

    /// <summary>
    /// Telegram Web'in sohbet listesi: satır "#kimlik" adresli bir bağlantıdır (<see cref="TelegramListMark"/>). Mesajlar okunmaz.
    /// </summary>
    static List<ChatListRow> TelegramWebRows(PageScope scope, string process, string title, double scale)
    {
        var page = scope.Page;
        var links = ChatLinks(scope, scale, out var how);
        var rows = new List<ChatListRow>();
        foreach (var link in links)
        {
            if (Info(link) is not { } info || info.Frame.IsEmpty) continue;
            var frame = info.Frame;
            if (frame.Height < 44 * scale || frame.Height > 120 * scale || frame.Width < 150 * scale) continue;
            if (frame.Left > page.Left + page.Width * 0.45 || frame.Left + frame.Width / 2 > page.Left + page.Width * 0.55) continue;
            if (frame.Top < page.Top - 2 * scale || frame.Bottom > page.Bottom + 2 * scale) continue;
            var (url, classes) = LinkInfo(link);
            if (TelegramListMark.From(url, classes) is not { } mark) continue;
            var chat = new ChatIdentity(process, "", title, IntPtr.Zero, null, null) { PeerId = mark.PeerId };
            rows.Add(new ChatListRow(mark.Key ?? "", frame, RowClock(link, frame)) { NameKey = chat.NameKey, Checked = mark.Checked });
        }
        LastListTrace = $"Telegram Web · {how} · {links.Count} bağlantı · {rows.Count} kişi · {rows.Count(r => r.Checked)} işaretli";
        return rows;
    }

    /// <summary>Satırın sağ üstündeki saat ("14:02"); bugünkü sohbeti gösterir.</summary>
    static string? RowClock(AutomationElement row, Rect frame)
    {
        AutomationElementCollection texts;
        // Chromium bağlantının içindeki yazıları denetim saymaz: ham ağaçta aranır.
        var cache = Cache();
        cache.TreeFilter = Automation.RawViewCondition;
        using (cache.Activate()) texts = row.FindAll(TreeScope.Descendants, Texts);
        foreach (AutomationElement text in texts)
            if (Info(text) is { } t && !t.Frame.IsEmpty && t.Frame.Left + t.Frame.Width / 2 > frame.Left + frame.Width * 0.75
                && t.Frame.Top + t.Frame.Height / 2 < frame.Top + frame.Height / 2 && TelegramListMark.Clock(t.Text) is { } time) return time;
        return null;
    }

    static string? ProfileUsername(PageScope scope, string peer)
    {
        lock (telegramLock)
            if (profileScan.Peer == peer && (profileScan.Username is not null || Environment.TickCount64 - profileScan.At < Math.Max(2000, profileScan.Cost * 20))) return profileScan.Username;
        var watch = Stopwatch.StartNew();
        var username = ScanProfile(scope);
        var cost = watch.ElapsedMilliseconds;
        lock (telegramLock) if (profileOwner is { } owner && owner.Peer != peer && owner.Username == username) username = null;
        if (username is not null)
        {
            // Sohbet değişirken önceki kişinin profili ~300 ms daha ekranda kalır (geçiş canlandırması) ama adres yenisidir:
            // ad ancak canlandırma bittikten sonra da aynıysa ve adres değişmediyse bu kişinindir.
            Thread.Sleep(600);
            if (ScanProfile(scope) != username || TelegramWeb.FromUrl(Address(scope.Doc))?.PeerId != peer) username = null;
        }
        lock (telegramLock)
        {
            profileScan = (peer, Environment.TickCount64, username, cost);
            if (username is not null) profileOwner = (peer, username);
        }
        return username;
    }

    static string? ScanProfile(PageScope scope)
    {
        try
        {
            AutomationElement? label;
            using (Cache().Activate()) label = scope.Doc.FindFirst(TreeScope.Descendants, new AndCondition(UsernameLabel, NotOffscreen));
            if (label is not null) return AroundLabel(scope.Doc, label);
            AutomationElementCollection rows;
            using (Cache().Activate()) rows = scope.Doc.FindAll(TreeScope.Descendants, new AndCondition(UsernameRows, NotOffscreen));
            foreach (AutomationElement row in rows)
                if (Info(row) is { Text.Length: > 5 and < 80 } info && TelegramWeb.FromProfileRow(info.Text) is { } found) return found;
        }
        catch { }
        return null;
    }

    /// <summary>
    /// "Username" etiketinin satırındaki "@ad". Satırın kendisi (rolsüz div) UI Automation ağacında görünmez, bu yüzden satır
    /// KONUMDAN bulunur: etiketle aynı sol hizada, hemen üstünde ya da altında. Mesajlardaki "@ad" bu hizada değildir.
    /// </summary>
    static string? AroundLabel(AutomationElement document, AutomationElement label)
    {
        var at = label.Current.BoundingRectangle;
        if (at.IsEmpty) return null;
        AutomationElementCollection texts;
        using (Cache().Activate()) texts = document.FindAll(TreeScope.Descendants, Texts);
        foreach (AutomationElement text in texts)
        {
            var name = (text.Cached.Name ?? "").Trim();
            if (name.Length is < 5 or > 33 || name[0] != '@') continue;
            var box = text.Cached.BoundingRectangle;
            if (box.IsEmpty || !TelegramWeb.SameProfileRow(at.X, at.Y, at.Height, box.X, box.Y)) continue;
            if (TelegramName.Parse(name) is { Length: > 0 } username) return username;
        }
        return null;
    }
}
