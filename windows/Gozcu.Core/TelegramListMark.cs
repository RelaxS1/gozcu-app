using System.Text.RegularExpressions;

namespace Gozcu.Core;

/// <summary>
/// Telegram Web'in sohbet listesindeki satır kimin? Satır "#kimlik" adresli bir bağlantıdır; K sürümünde Gözcü'nün Ferdium'a
/// koyduğu <c>user.js</c> satırın sınıfına "gozcu-tg-&lt;kimlik&gt;-@ad" (kullanıcı adı yoksa "-yok") yazar.
/// (Mac: GozcuCore/Payda/TelegramListMark.swift.)
/// </summary>
/// <param name="Checked">Telegram'a soruldu: <c>Username</c> boşsa kişinin kullanıcı adı gerçekten yok.</param>
public sealed record TelegramListMark(string PeerId, string? Username, bool Checked)
{
    /// <summary>Payda anahtarı: kullanıcı adı, adı olmadığı kesinse kimlik (<see cref="TelegramId"/>); bilinmiyorsa null.</summary>
    public string? Key => Username ?? (Checked ? TelegramId.Key(PeerId) : null);

    /// <summary>Grup, kanal, Telegram'ın kendi hesabı ya da sohbet satırı olmayan bağlantı → null.</summary>
    public static TelegramListMark? From(string? url, string? classes)
    {
        if (TelegramWeb.FromUrl(url)?.PeerId is not { } peer || peer.StartsWith('-') || peer == "777000") return null;
        // Satır başka kişiye geçmiş ama işareti yenilenmemişse eski kişinin adı alınmaz.
        var prefix = $"gozcu-tg-{peer}-";
        var value = (classes ?? "").Split(' ').FirstOrDefault(c => c.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
        var name = value is null ? null : TelegramName.Parse(value);
        if (string.IsNullOrEmpty(name)) name = null;
        return new(peer, name, name is not null || value == "yok");
    }

    static readonly Regex Time = new(@"\A(\d{1,2}[:.]\d{2})(\s?[AaPp]\.?[Mm]\.?)?\z");

    /// <summary>Satırın saati: "14:02" ya da 12 saatlik "2:02 PM" (yalnız "bugün yazışıldı mı" için; öğleden önce/sonra atılır).</summary>
    public static string? Clock(string text) => Time.Match(text.Trim()) is { Success: true } m ? m.Groups[1].Value : null;
}
