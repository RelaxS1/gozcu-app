using System.Globalization;
using System.Text.RegularExpressions;

namespace Gozcu.Core;

/// <summary>Kullanıcının yazdığı metinde Payda'da kayıtlı bir banka adı geçiyor mu? Birden çoksa en SON geçen.</summary>
public static class BankDetector
{
    public static string? LastBank(string text, IEnumerable<string> banks)
    {
        string? bestName = null;
        var bestOffset = -1;
        foreach (var bank in banks)
        {
            var offset = TextFolding.LastWordMatch(bank, text);
            if (offset is null) continue;
            if (bestName is null || offset > bestOffset || (offset == bestOffset && bank.Length > bestName.Length))
            {
                bestName = bank;
                bestOffset = offset.Value;
            }
        }
        return bestName;
    }
}

public sealed record DetectedPrice(double Amount, string Currency, string Evidence);

/// <summary>
/// Yazılan metindeki SON fiyat: "55.-" (İsviçre → CHF), "55 CHF", "CHF 55", "55 Fr.", "55€", "€55", "55 EUR",
/// "55 TL", "₺55", "55 TRY" (→ TL), "$55", "55 USD". Para işareti olmayan çıplak sayı fiyat sayılmaz.
/// </summary>
public static class PriceDetector
{
    const string Number = @"(\d{1,6}(?:[.,]\d{3})*(?:[.,]\d{1,2})?)";
    static readonly Regex Suffix = new(Number + @"\s?(\.-|\.–|,-|,–|₺|€|\$|chf|fr\.?|eur|euro|tl|try|lira|usd)(?![a-zçğıöşü])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Prefix = new(@"(?<![a-zçğıöşü])(₺|€|\$|chf|fr\.?|eur|tl|usd)\s?" + Number,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static DetectedPrice? LastPrice(string text)
    {
        var candidates = new List<(int Location, DetectedPrice Price)>();
        foreach (Match m in Suffix.Matches(text ?? ""))
        {
            var amount = Parse(m.Groups[1].Value);
            if (amount is null) continue;
            candidates.Add((m.Index, new DetectedPrice(amount.Value, CurrencyOf(m.Groups[2].Value), m.Value)));
        }
        foreach (Match m in Prefix.Matches(text ?? ""))
        {
            var amount = Parse(m.Groups[2].Value);
            if (amount is null) continue;
            candidates.Add((m.Index, new DetectedPrice(amount.Value, CurrencyOf(m.Groups[1].Value), m.Value)));
        }
        return candidates.Count == 0 ? null : candidates.MaxBy(c => c.Location).Price;
    }

    /// <summary>"1.250" → 1250, "55,50" → 55.5, "55.5" → 55.5.</summary>
    public static double? Parse(string raw)
    {
        var text = raw;
        var last = text.LastIndexOfAny(['.', ',']);
        if (last >= 0)
        {
            var decimals = text.Length - last - 1;
            if (decimals == 3) text = text.Replace(".", "").Replace(",", "");
            else text = new string(text[..last].Where(char.IsDigit).ToArray()) + "." + text[(last + 1)..];
        }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    public static string CurrencyOf(string mark) => mark.ToLowerInvariant() switch
    {
        ".-" or ".–" or ",-" or ",–" or "chf" or "fr" or "fr." => "CHF",
        "€" or "eur" or "euro" => "EUR",
        "$" or "usd" => "USD",
        _ => "TL",
    };
}

/// <summary>Fiyat listesinden, yazılan fiyatın geçtiği satıra bakarak satış kategorisini TAHMİN eder.</summary>
public static class CategoryGuesser
{
    public static string? Guess(DetectedPrice price, string priceList, IReadOnlyList<string> categories)
    {
        var lines = (priceList ?? "").Split('\n', '\r').Where(l => l.Length > 0);
        var line = lines.FirstOrDefault(l => PriceDetector.LastPrice(l)?.Amount == price.Amount);
        return line is null ? null : GuessLine(line, categories);
    }

    public static string? GuessLine(string line, IReadOnlyList<string> categories)
    {
        var folded = TextFolding.Fold(line);
        string? best = null;
        int bestOffset = int.MaxValue, bestLength = 0;
        foreach (var category in categories)
        {
            foreach (var alias in Aliases(category))
            {
                var offset = folded.IndexOf(alias, StringComparison.Ordinal);
                if (offset < 0) continue;
                if (best is null || offset < bestOffset || (offset == bestOffset && alias.Length > bestLength))
                {
                    best = category;
                    bestOffset = offset;
                    bestLength = alias.Length;
                }
            }
        }
        return best;
    }

    internal static List<string> Aliases(string category)
    {
        var name = TextFolding.Fold(category);
        var result = new List<string> { name };
        (string[] Keys, string[] Aliases)[] groups =
        [
            (["foto", "resim", "bild", "pic"], ["bilder", "bild", "foto", "fotograf", "resim", "pics", "photo"]),
            (["video"], ["videos", "video", "vid"]),
            (["sexchat"], ["sexchat", "sex chat", "chat"]),
            (["sohbet"], ["sohbet", "chat"]),
            (["domina"], ["domina", "dominachat"]),
            (["dick", "rating"], ["dickrating", "dick rating", "dick-rating", "rating", "bewertung"]),
            (["bahsis", "tip"], ["bahsis", "trinkgeld", "tip"]),
        ];
        foreach (var group in groups)
            if (group.Keys.Any(name.Contains)) result.AddRange(group.Aliases);
        return result.Where(a => a.Length > 0).Distinct().ToList();
    }
}
