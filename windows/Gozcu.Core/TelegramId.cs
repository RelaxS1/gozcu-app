namespace Gozcu.Core;

/// <summary>
/// Kullanıcı adı olmayan Telegram kişisinin Payda anahtarı: "@tg__&lt;kimlik&gt;". Kimlik kişiye özeldir, hiç değişmez ve her cihazda
/// aynıdır. Payda bu yazımı kullanıcı adı olarak kabul eder; Telegram art arda iki alt çizgiye izin vermediği için gerçek bir adla
/// çakışamaz. (Mac: GozcuCore/Payda/TelegramID.swift.)
/// </summary>
public static class TelegramId
{
    const string Prefix = "@tg__";

    /// <summary>Grup/kanal (eksi kimlik) ve Telegram'ın kendi hesabı için null.</summary>
    public static string? Key(string? peer) =>
        peer is { Length: >= 3 and <= 20 } && peer != "777000" && peer.All(char.IsAsciiDigit) ? Prefix + peer : null;

    /// <summary>Anahtarın taşıdığı kimlik; numara ya da gerçek kullanıcı adıysa null.</summary>
    public static string? PeerOf(string? value) =>
        value is not null && value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && Key(value[Prefix.Length..]) is not null ? value[Prefix.Length..] : null;

    /// <summary>Ekrandaki yazım: "Telegram #4102"; öbür değerler olduğu gibi.</summary>
    public static string? Display(string? value) => PeerOf(value) is { } peer ? "Telegram #" + peer : value;
}
