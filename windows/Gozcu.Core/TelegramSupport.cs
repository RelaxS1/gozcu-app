using System.Text.Json.Nodes;

namespace Gozcu.Core;

/// <summary>
/// Karşıdaki Payda sürümü Telegram kullanıcı adını müşteri anahtarı olarak tanıyor mu? Soru, hesabı BOŞ bir görüşme kaydıdır:
/// her iki sürüm de reddeder, hiçbir şey yazılmaz. Eski sürüm "numara geçersiz", yenisi "hangi hesap" der.
/// Mac karşılığı GozcuCore/Payda/TelegramSupport.swift.
/// </summary>
public static class TelegramSupport
{
    /// <summary>Rakamsız: eski Payda bundan numara çıkaramaz, kesin reddeder.</summary>
    public const string Probe = "@gozcudenetim";
    public const string NotYet = "Payda’nın şu anki sürümü Telegram kullanıcı adını tanımıyor; kayıt gönderilmedi (Payda güncellenince açılır). Şimdilik telefon numarası yaz.";

    public static bool Accepted(string error) => error.StartsWith("Hangi hesap", StringComparison.Ordinal);
    public static bool Refused(string error) => error.StartsWith("Geçerli numara", StringComparison.Ordinal);

    /// <summary>Gönderilecek kayıt müşteri olarak kullanıcı adı mı taşıyor (görüşme/engel/hatırlatma: phone, satış: customerPhone).</summary>
    public static bool CarriesUsername(JsonObject data) =>
        IsUsername(data["phone"]) || (data["data"] is JsonObject sale && IsUsername(sale["customerPhone"]));

    static bool IsUsername(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var text) && text.StartsWith('@');
}
