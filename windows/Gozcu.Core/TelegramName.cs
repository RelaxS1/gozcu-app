using System.Text.RegularExpressions;

namespace Gozcu.Core;

/// <summary>
/// Telegram kullanıcı adı — Payda sunucusundaki <c>kullaniciAdi</c> (functions/lib/core.js) ile birebir aynı kural
/// (Mac: GozcuCore/Payda/TelegramName.swift). Telegram'da müşteri çoğu zaman numarasızdır, yalnız @ad ile tanınır.
/// </summary>
public static class TelegramName
{
    static readonly Regex Valid = new(@"\A[A-Za-z][A-Za-z0-9_]{3,31}\z");
    static readonly Regex Link = new(@"\A(?:https?://)?(?:www\.)?(?:t|telegram)\.me/(.*)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex LinkedNumber = new(@"\A\+?[0-9]{8,15}\z");
    static readonly Regex Invisible = new("[\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]");

    /// <summary>
    /// null = kullanıcı adı yazımı değil (numara olabilir); "" = kullanıcı adı yazılmak istenmiş ama geçersiz; "@AliVeli" = geçerli.
    /// Kabul: "@ad", "t.me/ad". Çıplak "ad" yalnız <paramref name="bare"/> ile (elle yazılan kutu).
    /// </summary>
    public static string? Parse(string? raw, bool bare = false)
    {
        var text = raw ?? "";
        if (text.Length > 120) text = text[..120];
        text = Invisible.Replace(text, "").Trim();
        var link = Link.Match(text);
        if (link.Success)
        {
            var target = link.Groups[1].Value;
            if (LinkedNumber.IsMatch(target)) return null;   // t.me/+4179… = numara bağlantısı
            target = Regex.Replace(target, @"[?#].*\z", "", RegexOptions.Singleline);
            if (target.EndsWith('/')) target = target[..^1];
            if (target.StartsWith('@')) target = target[1..];
            return Check(target);
        }
        if (text.StartsWith('@')) return Check(text[1..]);
        return bare && Valid.IsMatch(text) ? "@" + text : null;
    }

    static string Check(string name) => Valid.IsMatch(name) ? "@" + name : "";
}
