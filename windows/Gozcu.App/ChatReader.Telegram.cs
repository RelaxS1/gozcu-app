using System.Text;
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
    /// <summary>Sayfa kimliği → Telegram Web mi. Hesabın sayfası başka siteye dönmediği için her okumada yeniden sorulmaz.</summary>
    static readonly Dictionary<string, (bool Telegram, long At)> telegramPages = new();
    /// <summary>Profil satırı araması pahalıdır: aynı kişi için en çok 2 sn'de bir.</summary>
    static (string Peer, long At, string? Username) profileScan;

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

    static TelegramWeb? ReadTelegramWeb(PageScope scope, StringBuilder trace)
    {
        var id = IdOf(scope.Doc);
        lock (telegramLock)
            if (id.Length > 0 && telegramPages.TryGetValue(id, out var known) && !known.Telegram && Environment.TickCount64 - known.At < 60_000) return null;
        var web = TelegramWeb.FromUrl(Address(scope.Doc));
        lock (telegramLock)
        {
            if (telegramPages.Count > 64) telegramPages.Clear();
            telegramPages[id] = (web is not null, Environment.TickCount64);
        }
        if (web is null) return null;
        trace.Append(web.Username is not null ? "Telegram Web adresinde kullanıcı adı · " : web.PeerId is not null ? "Telegram Web kişi kimliği · " : "Telegram Web, sohbet seçili değil · ");
        if (web.PeerId is not { } peer || peer.StartsWith('-')) return web;
        if (ProfileUsername(scope, peer) is not { } username) return web;
        trace.Append("profilde kullanıcı adı · ");
        return new TelegramWeb(username, peer);
    }

    static string? ProfileUsername(PageScope scope, string peer)
    {
        lock (telegramLock)
            if (profileScan.Peer == peer && (profileScan.Username is not null || Environment.TickCount64 - profileScan.At < 2000)) return profileScan.Username;
        var username = ScanProfile(scope);
        if (username is not null)
        {
            // Sohbet değişirken önceki kişinin profili ~300 ms daha ekranda kalır (geçiş canlandırması) ama adres yenisidir:
            // ad ancak canlandırma bittikten sonra da aynıysa ve adres değişmediyse bu kişinindir.
            Thread.Sleep(600);
            if (ScanProfile(scope) != username || TelegramWeb.FromUrl(Address(scope.Doc))?.PeerId != peer) username = null;
        }
        lock (telegramLock) profileScan = (peer, Environment.TickCount64, username);
        return username;
    }

    static string? ScanProfile(PageScope scope)
    {
        try
        {
            AutomationElement? label;
            using (Cache().Activate()) label = scope.Doc.FindFirst(TreeScope.Descendants, new AndCondition(NotOffscreen, UsernameLabel));
            if (label is not null) return AroundLabel(label);
            AutomationElementCollection rows;
            using (Cache().Activate()) rows = scope.Doc.FindAll(TreeScope.Descendants, new AndCondition(NotOffscreen, UsernameRows));
            foreach (AutomationElement row in rows)
                if (Info(row) is { Text.Length: > 5 and < 80 } info && TelegramWeb.FromProfileRow(info.Text) is { } found) return found;
        }
        catch { }
        return null;
    }

    /// <summary>"Username" etiketinin satırı: en çok üç kat yukarıda, etiketle aynı satırdaki "@ad".</summary>
    static string? AroundLabel(AutomationElement label)
    {
        var walker = TreeWalker.ControlViewWalker;
        var node = label;
        for (var i = 0; i < 3; i++)
        {
            node = walker.GetParent(node);
            if (node is null || node.Current.BoundingRectangle.Height > 160) return null;
            if (TelegramWeb.FromProfileRow(node.Current.Name ?? "") is { } whole) return whole;
            foreach (AutomationElement text in node.FindAll(TreeScope.Descendants, Texts))
                if ((text.Current.Name ?? "").Trim() is { Length: > 4 } name && name[0] == '@' && TelegramName.Parse(name) is { Length: > 0 } username) return username;
        }
        return null;
    }
}
