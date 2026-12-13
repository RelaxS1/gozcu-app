using System.Globalization;
using System.Text;

namespace Gozcu.Core;

/// <summary>Türkçe/Almanca metni karşılaştırma için sadeleştirir: küçük harf (tr), aksansız ("İş Bankası" → "is bankasi").</summary>
public static class TextFolding
{
    static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public static string Fold(string text)
    {
        var lower = (text ?? "").ToLower(Tr);
        var decomposed = lower.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch == 'ı' ? 'i' : ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    static bool IsWordChar(char c) => char.IsLetterOrDigit(c);

    /// <summary>needle, haystack içinde kelime sınırlarıyla geçiyorsa SON geçişin başlangıç ofseti; yoksa null.</summary>
    public static int? LastWordMatch(string needle, string haystack)
    {
        var hay = Fold(haystack);
        var pin = Fold(needle).Trim();
        if (pin.Length == 0 || pin.Length > hay.Length) return null;
        for (var index = hay.Length - pin.Length; index >= 0; index--)
        {
            if (string.CompareOrdinal(hay, index, pin, 0, pin.Length) != 0) continue;
            var before = index == 0 || !IsWordChar(hay[index - 1]);
            var after = index + pin.Length == hay.Length || !IsWordChar(hay[index + pin.Length]);
            if (before && after) return index;
        }
        return null;
    }
}

/// <summary>Sohbet başlığı: WhatsApp "Ad Soyad, durum" ya da "+41 79 …, durum" yazar (yön işaretleriyle).</summary>
public static class ChatHeader
{
    const string Marks = "‎‏‪‫‬⁦⁧⁨⁩";

    public static string Subject(string text)
    {
        var cleaned = new string((text ?? "").Where(c => !Marks.Contains(c)).ToArray());
        var comma = cleaned.IndexOf(',');
        return (comma >= 0 ? cleaned[..comma] : cleaned).Trim();
    }
}

/// <summary>
/// Payda'nın müşteri anahtarı kuralları (functions/lib/core.js normPhone / canonPhone ile birebir).
/// </summary>
public static class PaydaPhone
{
    public static string Normalize(string raw)
    {
        var limited = (raw ?? "").Length > 30 ? raw![..30] : raw ?? "";
        var kept = new string(limited.Where(c => c is >= '0' and <= '9' or '+').ToArray());
        return kept.Length > 20 ? kept[..20] : kept;
    }

    const string Allowed = " +-(). ‪‬‎‏";

    /// <summary>Ekrandaki metin bir telefon numarası mı (sohbet başlığı için)? Normalize hâli ya da null.</summary>
    public static string? Detect(string text)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0 || trimmed.Length > 24) return null;
        if (!trimmed.All(c => char.IsDigit(c) || Allowed.Contains(c))) return null;
        var normalized = Normalize(trimmed);
        var digits = normalized.Count(char.IsDigit);
        if (digits < 8 || digits > 15) return null;
        var plus = normalized.IndexOf('+');
        if (plus > 0) return null;
        return normalized;
    }

    /// <summary>OCR only suggests a single visible, international number on a standalone line.</summary>
    public static string? SuggestFromHeader(IEnumerable<string> lines)
    {
        var numbers = lines.Select(Detect).OfType<string>().Distinct().Take(2).ToArray();
        return numbers.Length == 1 && (numbers[0].StartsWith('+') || numbers[0].StartsWith("00"))
            && numbers[0].Count(c => c == '+') <= 1 ? numbers[0] : null;
    }

    /// <summary>Müşteri kartı belge kimliği — Payda canonPhone: yalnız rakamlar; 90…(12) ve 0…(11) → son 10 hane.</summary>
    public static string Canonical(string raw)
    {
        var src = raw ?? "";
        if (src.Length > 30) src = src[..30];
        var digits = new string(src.Where(char.IsDigit).ToArray());
        if (digits.Length > 20) digits = digits[..20];
        if (digits.Length == 12 && digits.StartsWith("90")) return digits[^10..];
        if (digits.Length == 11 && digits.StartsWith('0')) return digits[^10..];
        return digits;
    }

    /// <summary>Kart aranacak belge kimlikleri. "0041…" Payda'da ayrı kart olduğu için o biçim de denenir.</summary>
    public static List<string> LookupCandidates(string raw)
    {
        var canonical = Canonical(raw);
        if (canonical.Length == 0) return [];
        var result = new List<string> { canonical };
        if (canonical.StartsWith("00")) result.Add(canonical[2..]);
        else if (canonical.Length > 10) result.Add("00" + canonical);
        return result;
    }

    /// <summary>Günlük ve ekran dışı çıktılar için: yalnız son 4 rakam.</summary>
    public static string Mask(string? phone)
    {
        if (string.IsNullOrEmpty(phone)) return "-";
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length <= 4 ? "…" + digits : "…" + digits[^4..];
    }
}
