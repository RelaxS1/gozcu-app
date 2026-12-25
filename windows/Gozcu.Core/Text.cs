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

    // Katlanmış biçim (küçük harf, aksansız): "Bugün" → "bugun", "Çarşamba" → "carsamba".
    static readonly HashSet<string> Days = new(StringComparer.Ordinal)
    {
        "bugun", "dun", "today", "yesterday", "heute", "gestern", "vorgestern", "aujourd'hui", "aujourdhui", "hier",
        "oggi", "ieri", "hoy", "ayer",
        "pazartesi", "sali", "carsamba", "persembe", "cuma", "cumartesi", "pazar",
        "montag", "dienstag", "mittwoch", "donnerstag", "freitag", "samstag", "sonntag",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
        "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche",
        "lunedi", "martedi", "mercoledi", "giovedi", "venerdi", "sabato", "domenica",
    };

    static readonly string[] Months =
    [
        "ocak", "subat", "mart", "nisan", "mayis", "haziran", "temmuz", "agustos", "eylul", "ekim", "kasim", "aralik",
        "januar", "jänner", "janner", "februar", "marz", "april", "mai", "juni", "juli", "august", "september", "oktober", "november", "dezember",
        "january", "february", "march", "may", "june", "july", "october", "december",
        "janvier", "fevrier", "mars", "avril", "juin", "juillet", "aout", "septembre", "octobre", "novembre", "decembre",
        "gennaio", "febbraio", "marzo", "aprile", "maggio", "giugno", "luglio", "agosto", "settembre", "ottobre", "dicembre",
    ];

    // WhatsApp'ın sohbet bölmesindeki düğme ve bilgi yazıları (başlığın hemen altında durabilir).
    static readonly HashSet<string> Controls = new(StringComparer.Ordinal)
    {
        "engelle", "engeli kaldir", "kisilere ekle", "kisi ekle", "sikayet et", "rapor et", "bildir", "tamam", "devam",
        "block", "unblock", "add", "add to contacts", "report", "ok", "continue",
        "blockieren", "blockierung aufheben", "hinzufugen", "zu kontakten hinzufugen", "melden",
        "bloquer", "debloquer", "ajouter", "ajouter aux contacts", "signaler",
        "blocca", "sblocca", "aggiungi", "aggiungi ai contatti", "segnala",
        "siz", "sen", "biz", "you", "du", "sie", "vous", "tu", "mesaj", "message", "nachricht", "menu", "menü", "ara", "search", "suchen",
        "yeni mesajlar", "new messages", "neue nachrichten", "nouveaux messages",
    };

    static readonly System.Text.RegularExpressions.Regex DateLike = new(
        @"^(\d{1,2}[./-]\d{1,2}[./-]\d{2,4}|\d{4}-\d{2}-\d{2}|\d{1,2}\.?\s+\p{L}+\.?(\s+\d{4})?|\p{L}+\.?\s+\d{1,2}(,\s*\d{4})?|\d+\s+(okunmamis mesaj|unread messages?|ungelesene nachrichten?|messages? non lus?|messaggi non letti|messaggio non letto))$");

    /// <summary>
    /// Kişi adı OLAMAYACAK ekran yazısı: gün ayırıcıları ("Bugün", "Dün", gün adları, tarihler), okunmamış ayırıcısı ve
    /// WhatsApp düğmeleri ("Engelle", "Kişilere ekle"). Başlık şeridi okunurken başlığın altındaki bu yazılar ad sanılırsa
    /// kart yanlış "kişi" gösterir; o ada kaydedilen numara da her sohbete yapışır (Windows, 3.4.1 öncesi).
    /// </summary>
    public static bool NotAName(string text)
    {
        var folded = TextFolding.Fold(Subject(text)).Trim().TrimEnd('.', ':');
        if (folded.Length == 0) return true;
        if (Days.Contains(folded) || Controls.Contains(folded)) return true;
        if (Months.Contains(folded)) return true;
        if (DateLike.IsMatch(folded))
        {
            // "5 aralik", "aralik 5", "5. dezember 2026": sayının yanındaki kelime ay adıysa tarih.
            var words = System.Text.RegularExpressions.Regex.Matches(folded, @"\p{L}+").Select(m => m.Value).ToList();
            if (words.Count == 0 || words.All(w => Months.Contains(w) || w is "okunmamis" or "mesaj" or "unread" or "message" or "messages"
                    or "ungelesene" or "ungelesen" or "nachricht" or "nachrichten" or "non" or "lu" or "lus" or "messaggi" or "messaggio" or "letti" or "letto"))
                return true;
        }
        return false;
    }
}

/// <summary>
/// Payda'nın müşteri anahtarı kuralları (functions/lib/core.js normPhone / canonPhone ile birebir).
/// </summary>
public static class PaydaPhone
{
    /// <summary>Sohbet başlığından ya da kayıttan gelen değer: "@AliVeli" (Telegram) ya da numara. Geçersiz kullanıcı adı "" döner.</summary>
    public static string Normalize(string raw)
    {
        if (TelegramName.Parse(raw) is { } name) return name;
        var limited = (raw ?? "").Length > 30 ? raw![..30] : raw ?? "";
        var kept = new string(limited.Where(c => c is >= '0' and <= '9' or '+').ToArray());
        return kept.Length > 20 ? kept[..20] : kept;
    }

    /// <summary>
    /// Formda ELLE yazılan müşteri: numara, "@ad", "t.me/ad" ya da yalnız "ad". Ne numara ne geçerli ad ise "" (Payda'nın
    /// kendi formuyla aynı kural); boş kutu da "" döner.
    /// </summary>
    public static string NormalizeTyped(string raw) => TelegramName.Parse(raw, bare: true) ?? Normalize(raw);

    /// <summary>Bu müşteri Telegram kullanıcı adıyla mı kayıtlı?</summary>
    public static bool IsUsername(string? value) => !string.IsNullOrEmpty(value) && TelegramName.Parse(value) is { Length: > 0 };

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
        // Kullanıcı adı: "@aliveli" — Telegram büyük/küçük harf ayırmaz, "@" anahtarda kalır (numarayla çakışmaz).
        if (TelegramName.Parse(raw) is { } name) return name.ToLowerInvariant();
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
        if (canonical[0] == '@') return result;
        if (canonical.StartsWith("00")) result.Add(canonical[2..]);
        else if (canonical.Length > 10) result.Add("00" + canonical);
        return result;
    }

    /// <summary>Günlük ve ekran dışı çıktılar için: yalnız son 4 rakam.</summary>
    public static string Mask(string? phone)
    {
        if (string.IsNullOrEmpty(phone)) return "-";
        if (IsUsername(phone)) return "@…" + phone[^2..];
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length <= 4 ? "…" + digits : "…" + digits[^4..];
    }
}
