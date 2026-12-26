using System.Text.RegularExpressions;

namespace Gozcu.Core;

/// <summary>
/// Telegram Web'in açık sohbeti adres çubuğundaki değerden okunur (sayfa kaynağından doğrulandı):
/// K sürümü kullanıcı adı varsa "#@ad", yoksa "#kimlik" yazar (tweb appImManager.overrideHash);
/// A sürümü her zaman "#kimlik" ya da "#kimlik_konu" yazar (telegram-tt util/routing.ts).
/// Kişinin görünen adı Telegram'da benzersiz değildir ("Anna"); kimlik ise kişiye özeldir.
/// (Mac: GozcuCore/Payda/TelegramWeb.swift.)
/// </summary>
public sealed record TelegramWeb(string? Username, string? PeerId)
{
    static readonly Regex Peer = new(@"\A-?[0-9]{3,20}(?=\z|[_/?&])");
    /// <summary>Profildeki satırın etiketi (Telegram'ın kendi dil dosyaları).</summary>
    static readonly HashSet<string> Labels = new(StringComparer.OrdinalIgnoreCase)
        { "Username", "Kullanıcı Adı", "Kullanıcı adı", "Benutzername", "Nutzername", "Nom d'utilisateur", "Nom d’utilisateur", "Nome utente", "Nombre de usuario" };

    public static IReadOnlyCollection<string> UsernameLabels => Labels;

    /// <summary>Telegram Web sayfası değilse null; sohbet seçili değilse iki alan da boş.</summary>
    public static TelegramWeb? FromUrl(string? url)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") return null;
        if (!uri.Host.Equals("web.telegram.org", StringComparison.OrdinalIgnoreCase)) return null;
        return FromFragment(Uri.UnescapeDataString(uri.Fragment));
    }

    /// <summary>K sürümü (web.telegram.org/k): adres, kişinin kullanıcı adı varsa her zaman onu taşır.</summary>
    public static bool IsK(string? url) => FromUrl(url) is not null && new Uri(url!).AbsolutePath.StartsWith("/k", StringComparison.Ordinal);

    public static TelegramWeb FromFragment(string fragment)
    {
        var text = fragment.StartsWith('#') ? fragment[1..] : fragment;
        // "_" hem addaki karakter hem ayraçtır: adın tamamı alınır, yalnız sondaki "/…" ya da "?…" atılır.
        var name = Regex.Match(text, @"\A@[A-Za-z][A-Za-z0-9_]{3,31}(?=\z|[/?&])");
        if (name.Success) return new TelegramWeb(name.Value, null);
        var peer = Peer.Match(text);
        return new TelegramWeb(null, peer.Success ? peer.Value : null);
    }

    /// <summary>Ad ile "Username" etiketi aynı profil satırında mı: aynı sol hiza, biri ötekinin hemen altında.</summary>
    public static bool SameProfileRow(double labelX, double labelY, double labelHeight, double nameX, double nameY) =>
        Math.Abs(labelX - nameX) <= labelHeight && Math.Abs(labelY - nameY) <= labelHeight * 2.5;

    /// <summary>
    /// Açık profildeki satır: düğmenin tüm adı "@ad Username" biçimindedir. Etiket şart: mesajda geçen başka bir "@ad" alınmaz.
    /// </summary>
    public static string? FromProfileRow(string text)
    {
        var parts = Regex.Match(text.Trim(), @"\A(@?[A-Za-z][A-Za-z0-9_]{3,31})\s+(.+)\z", RegexOptions.Singleline);
        if (!parts.Success || !Labels.Contains(parts.Groups[2].Value.Trim())) return null;
        return TelegramName.Parse(parts.Groups[1].Value, bare: true) is { Length: > 0 } name ? name : null;
    }
}
