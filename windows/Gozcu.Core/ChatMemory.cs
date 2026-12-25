namespace Gozcu.Core;

/// <summary>
/// Kişi → numara/kullanıcı adı hafızasının kuralı (Mac: GozcuCore/Payda/ChatMemory.swift ile aynı).
/// Değer: numara, "@ad" ya da "" (bu görünen ad birden çok kişide var, kimseye bağlanmaz).
/// </summary>
public static class ChatMemory
{
    /// <summary>
    /// Sohbette okunan ile hatırlanandan hangisi müşteri anahtarıdır? Kullanıcı bu kişi için numara yazdıysa Payda kartı numaradadır:
    /// profilde kullanıcı adı okunması kartı değiştirmez.
    /// </summary>
    public static (string? Value, bool FromMemory) Resolve(string? known, string? read)
    {
        if (string.IsNullOrEmpty(known)) known = null;
        if (read is null) return (known, known is not null);
        return known is not null && PaydaPhone.IsUsername(read) && !PaydaPhone.IsUsername(known) ? (known, true) : (read, false);
    }

    /// <param name="unique">Anahtar tek kişiyi gösterir (Telegram kişi kimliği, WhatsApp'ta rehber adı). Telegram'da görünen ad benzersiz değildir.</param>
    /// <param name="typed">Kullanıcı elle yazdı (düzeltme sayılır); değilse profilden okundu.</param>
    public static string Learn(string? known, string value, bool unique, bool typed)
    {
        if (known is null) return value;
        if (known.Length == 0) return unique ? value : "";
        if (PaydaPhone.Canonical(known) == PaydaPhone.Canonical(value)) return known;
        if (!typed && PaydaPhone.IsUsername(value) && !PaydaPhone.IsUsername(known)) return known;
        return unique ? value : "";
    }
}
