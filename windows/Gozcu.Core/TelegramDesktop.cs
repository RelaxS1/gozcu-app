using System.Text.RegularExpressions;

namespace Gozcu.Core;

/// <summary>Pencerede görünen bir yazı ya da düğme (ekran pikseli).</summary>
public sealed record ScreenText(string Text, double X, double Y, double Width, double Height);

/// <summary>
/// Windows'taki Telegram uygulaması (Telegram Desktop; kaynak kodundan doğrulandı). Açık kişinin adı pencere başlığındadır
/// (window/main_window.cpp updateTitle); kullanıcı adı yalnız sağdaki "Bilgi" sütununda, "@ad" ve altında "Kullanıcı adı"
/// etiketiyle yazar (info_profile_actions.cpp). Sütun bir kez açılınca her sohbette o kişinin bilgisiyle açık kalır.
/// </summary>
public static class TelegramDesktop
{
    // Telegram'ın kendi dil dosyaları: en, tr, de, fr, it, es.
    static readonly HashSet<string> Call = Set("Call", "Ara", "Anrufen", "Appeler", "Chiama", "Llamar");
    static readonly HashSet<string> Info = Set("Info", "Bilgi", "Infos", "Información");
    static readonly HashSet<string> Menu = Set("Chat menu", "Sohbet menü", "Chatmenü", "Menu des échanges", "Menu chat", "Menú de chat");
    static readonly HashSet<string> Mobile = Set("Mobile", "Mobil", "Cellulare", "Móvil");
    static readonly HashSet<string> Also = Set("also", "ayrıca", "sowie", "aussi", "e", "también");
    // Yön işaretleri: Telegram adı bunlarla sarar (st::wrap_rtl); görünmezler.
    static readonly Regex Marks = new("[\u200E\u200F\u202A-\u202E\u2066-\u2069]");
    static readonly Regex Unread = new(@"\A\([0-9][0-9.,\s]*[KM]?\) ");
    static readonly Regex Total = new(@"\A(.+) \u2013 \([0-9]+\)\z", RegexOptions.Singleline);
    static readonly Regex Account = new(@"\A(.+) @ .+\z", RegexOptions.Singleline);

    static HashSet<string> Set(params string[] values) => new(values, StringComparer.OrdinalIgnoreCase);

    public static string Clean(string text) => Marks.Replace(text, "").Trim();

    /// <summary>
    /// Başlıktaki kişi adı için adaylar, en olasısı önce: "(3) Ad – (12)", birden çok hesapta "Ad @ hesap (12)", yoksa "Ad".
    /// Adın kendisinde " @ " geçebilir; hangisinin doğru olduğunu sütundaki ad söyler.
    /// </summary>
    public static IReadOnlyList<string> Names(string windowTitle)
    {
        var title = Unread.Replace(Clean(windowTitle), "");
        if (title.Length == 0 || title == "Telegram" || Regex.IsMatch(title, @"\ATelegram \([0-9]+\)\z")) return [];
        if (Total.Match(title) is { Success: true } total) return [total.Groups[1].Value.Trim()];
        return Account.Match(title) is { Success: true } account ? [account.Groups[1].Value.Trim(), title] : [title];
    }

    /// <summary>Sohbetin üst şeridi: arama düğmesi yalnız kişilerde vardır (grup, kanal, bot ve Kayıtlı Mesajlar'da yoktur).</summary>
    public sealed record TopBar(bool ChatOpen, bool IsPerson, int InfoButton);

    /// <param name="buttons">Pencerenin en üst şeridindeki düğmeler.</param>
    public static TopBar ReadTopBar(IReadOnlyList<ScreenText> buttons)
    {
        int Find(HashSet<string> labels) => buttons.Select((b, i) => (b, i)).Where(p => labels.Contains(Clean(p.b.Text)))
            .OrderByDescending(p => p.b.X).Select(p => (int?)p.i).FirstOrDefault() ?? -1;
        var call = Find(Call);
        var menu = Find(Menu);
        var info = Find(Info);
        // Aynı adlı düğme dar pencerede kişinin resmidir (solda) ve profili sohbetin yerine açar: yalnız sağdaki düğme kullanılır.
        if (info >= 0 && (call < 0 || buttons[info].X <= buttons[call].X)) info = -1;
        return new TopBar(call >= 0 || menu >= 0, call >= 0, info);
    }

    /// <summary>
    /// "Bilgi" sütunundaki kullanıcı adı, yoksa görünen telefon numarası. Sütunda sohbetin adı da yazmalı: sohbet değişirken
    /// önceki kişinin sütunu okunmaz. Mesajlardaki ya da biyografideki "@ad" alınmaz (altında "Kullanıcı adı" yazmaz).
    /// </summary>
    public static (string? Name, string? Key) FromPanel(IReadOnlyList<ScreenText> texts, IReadOnlyList<string> names)
    {
        (string Name, string Phone)? phone = null;
        foreach (var value in texts)
        {
            var text = Clean(value.Text);
            var username = text.StartsWith('@') && !text.Contains(' ') && TelegramName.Parse(text) is { Length: > 0 } u ? u : null;
            var number = username is null && text.StartsWith('+') && text.Count(char.IsAsciiDigit) >= 7 ? PaydaPhone.Normalize(text) : null;
            if (username is null && string.IsNullOrEmpty(number)) continue;
            var label = texts.Where(t => !ReferenceEquals(t, value) && Math.Abs(t.X - value.X) <= value.Height
                    && t.Y > value.Y && t.Y - value.Y <= value.Height * 2.5)
                .OrderBy(t => t.Y).Select(t => Clean(t.Text)).FirstOrDefault();
            if (label is null) continue;
            var owner = names.FirstOrDefault(n => texts.Any(t => t.Y < value.Y && t.X + t.Width > value.X - value.Height * 3 && Clean(t.Text) == n));
            if (owner is null) continue;
            if (username is not null && IsUsernameLabel(label)) return (owner, username);
            if (number is not null && Mobile.Contains(label)) phone ??= (owner, number);
        }
        return phone is { } found ? (found.Name, found.Phone) : (null, null);
    }

    /// <summary>"Kullanıcı adı"; birden çok adı olanda "ayrıca @ikinci, @ucuncu".</summary>
    static bool IsUsernameLabel(string label)
    {
        if (TelegramWeb.UsernameLabels.Contains(label, StringComparer.OrdinalIgnoreCase)) return true;
        var parts = label.Split(' ', 2);
        return parts.Length == 2 && Also.Contains(parts[0]) && parts[1].StartsWith('@');
    }
}
