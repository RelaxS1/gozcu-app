namespace Gozcu.Core;

/// <summary>Listedeki satırın Payda'daki karşılığı (Mac: GozcuCore/Payda/ChatListPerson.swift).</summary>
/// <param name="Key">Payda anahtarı: numara ya da "@ad".</param>
/// <param name="Unsaved">Ne numarası ne kullanıcı adı var, daha önce de yazılmamış: "Yeni".</param>
public readonly record struct ChatListPerson(string? Key, bool Unsaved)
{
    /// <param name="known">Bu kişi için hatırlanan numara/kullanıcı adı.</param>
    /// <returns>İkisi de boşsa kim olduğu bilinmiyor: etiket çizilmez (yanlış "Yeni" yazmaktansa boş).</returns>
    public static ChatListPerson Resolve(string? read, string? known, bool isChecked) =>
        ChatMemory.Resolve(known, string.IsNullOrEmpty(read) ? null : read).Value is { Length: > 0 } value ? new(value, false) : new(null, isChecked);

    /// <summary>Telegram uygulamasında satır yalnız görünen adla bilinir: listede iki kez geçen ad kimseye bağlanmaz.</summary>
    public static HashSet<string> UniqueNames(IEnumerable<string> names) =>
        names.Where(n => n.Length > 0).GroupBy(n => n).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();

    /// <summary>Telegram uygulaması satırı "Ad, Premium, 3 okunmamış mesaj, …" diye okutur.</summary>
    public static string DesktopRowName(string text)
    {
        text = TelegramDesktop.Clean(text);
        var end = text.IndexOf(", ", StringComparison.Ordinal);
        return (end < 0 ? text : text[..end]).Trim();
    }
}
