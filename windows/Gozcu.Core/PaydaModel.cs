namespace Gozcu.Core;

/// <summary>Payda görüşme formundaki "Ne istiyor?" kapalı listesi.</summary>
public static class PaydaRequest
{
    public static readonly (string Code, string Label)[] Options =
    [
        ("foto", "fotoğraf"), ("video", "video"), ("ozel-icerik", "özel içerik"), ("sesli", "sesli"),
        ("goruntulu", "görüntülü"), ("sohbet", "sohbet"), ("bulusma", "buluşma"), ("abonelik", "abonelik"),
        ("bedava", "bedava istiyor"), ("indirim", "indirim"), ("kisisel-bilgi", "kişisel bilgi"), ("belirsiz", "belirsiz"),
    ];

    public static string? CodeForCategory(string category)
    {
        var folded = TextFolding.Fold(category);
        foreach (var o in Options) if (TextFolding.Fold(o.Label) == folded) return o.Code;
        return folded is "resim" or "foto" or "fotograf" or "bilder" ? "foto" : null;
    }
}

/// <summary>Sohbet uygulamasındaki açık hesap adını (ör. Ferdium servisi) Payda hesabıyla eşleştirir.</summary>
public static class PaydaAccountMatch
{
    public static string? Match(string serviceName, IReadOnlyList<string> accounts)
    {
        var service = TextFolding.Fold(serviceName).Trim();
        if (service.Length == 0) return null;
        var exact = accounts.FirstOrDefault(a => TextFolding.Fold(a) == service);
        if (exact is not null) return exact;
        var containing = accounts.Where(a =>
        {
            var account = TextFolding.Fold(a);
            return account.Length >= 3 && (service.Contains(account) || account.Contains(service));
        }).ToList();
        return containing.Count == 1 ? containing[0] : null;
    }
}

/// <summary>Görüşmedeki "Ne istedi?" seçeneği. Id Payda türünün kendisi (kod listesinde "kod:&lt;kod&gt;"), Code Payda talep kodu.</summary>
public sealed record TouchOption(string Id, string Label, string Code);

/// <summary>
/// Formdaki "ne aldı / ne istedi" seçenekleri — Payda'nın AYNASI (sahip, 2026-12-07: "Gözcü'deki Payda, Payda'nın aynası
/// olmalı; Payda'daki seçenekleri alan müşteri ve almayan müşteri için gerekli yerlere koy"). Mac'teki PaydaCategories ile aynı.
/// Tek kaynak Payda projesinin "Tür" listesi (saleCats); Gözcü kendi listesini tutmaz, Payda'da olmayan seçenek göstermez.
/// Aldı (satış): satılabilen türler, Payda sırasıyla; cam/buluşma talepleri satış olamaz. Almadı (görüşme): önce o talepler,
/// sonra kalan türler. Payda'da hiç tür yoksa görüşmede Payda'nın kendi talep türü listesi (Payda web'de de o çıkar).
/// </summary>
public static class PaydaCategories
{
    public static List<string> SaleOptions(IEnumerable<string> paydaCategories)
    {
        var categories = Unique(paydaCategories);
        var sellable = categories.Where(c => !MeansNothingShown(RequestCode(c))).ToList();
        return sellable.Count == 0 ? categories : sellable;
    }

    public static List<TouchOption> TouchOptions(IEnumerable<string> paydaCategories)
    {
        var categories = Unique(paydaCategories);
        if (categories.Count == 0)
            return PaydaRequest.Options.Select(o => new TouchOption("kod:" + o.Code, o.Label, o.Code)).ToList();
        var requests = categories.Where(c => MeansNothingShown(RequestCode(c)));
        var rest = categories.Where(c => !MeansNothingShown(RequestCode(c)));
        return requests.Concat(rest).Select(c => new TouchOption(c, c, RequestCode(c))).ToList();
    }

    /// <summary>
    /// Sahip (2026-12-02): "Cam istiyor" ve "Buluşma istiyor" = hiçbir şey gösterilmedi → banka Görmedi, liste Göstermedim,
    /// sonuç Almadı (Payda'nın kendi düğmeleriyle aynı kayıt).
    /// </summary>
    public static readonly string[] NothingShownCodes = ["goruntulu", "bulusma"];
    public static bool MeansNothingShown(string code) => NothingShownCodes.Contains(code);

    /// <summary>Karttaki tek dokunuşların "ne istiyor" metni — Payda web'deki aynı düğmelerin yazdığıyla aynı.</summary>
    public static string QuickWant(string code) => code switch
    {
        "goruntulu" => "cam istiyor · dümdüz konuşuldu",
        "bulusma" => "buluşma istiyor",
        _ => PaydaRequest.Options.Where(o => o.Code == code).Select(o => o.Label).FirstOrDefault() ?? code,
    };

    /// <summary>Payda türü → Payda talep kodu (raporlarda sayılır); karşılığı yoksa boş.</summary>
    public static string RequestCode(string label)
    {
        var key = TextFolding.Fold(label);
        if (key.Contains("cam") || key.Contains("kamera") || key.Contains("goruntulu")) return "goruntulu";
        if (key.Contains("bulusma")) return "bulusma";
        if (key.Contains("sesli")) return "sesli";
        if (key == "sexchat") return "sohbet";
        return PaydaRequest.CodeForCategory(label) ?? "";
    }

    static List<string> Unique(IEnumerable<string> names)
    {
        var seen = new HashSet<string>();
        var result = new List<string>();
        foreach (var raw in names)
        {
            var name = raw.Trim();
            var key = TextFolding.Fold(name);
            if (key.Length == 0 || !seen.Add(key)) continue;
            result.Add(name);
        }
        return result;
    }
}

/// <summary>Payda projesinin form için gereken kapalı kümeleri.</summary>
public sealed record PaydaProjectConfig(string Id, string Name, List<string> Accounts, List<string> Banks,
    List<string> SaleCategories, List<string> Tones, List<string> PriceListTitles)
{
    /// <summary>
    /// Payda projesinde saleCats / tones alanı HİÇ YOKSA Payda'nın varsayılanları (sunucu VARSAYILAN_SALE_CATS /
    /// VARSAYILAN_TONES, web istemcisi aynı). Alan var ama boşsa yöneticinin kararıdır → boş kalır.
    /// </summary>
    public static readonly string[] DefaultSaleCategories = ["Sohbet", "Video", "Resim"];
    public static readonly string[] DefaultTones = ["Samimi", "Resmi", "Arkadaşça"];

    /// <summary>İçerik aynı mı (listeler sırasıyla)? Arka plan yenilemesi yalnız gerçekten değişince ekranı tazeler.</summary>
    public bool SameAs(PaydaProjectConfig? other) => other is not null && Id == other.Id && Name == other.Name
        && Accounts.SequenceEqual(other.Accounts) && Banks.SequenceEqual(other.Banks) && SaleCategories.SequenceEqual(other.SaleCategories)
        && Tones.SequenceEqual(other.Tones) && PriceListTitles.SequenceEqual(other.PriceListTitles);

    /// <summary>Payda'nın "fiyat listesi gösterilmedi" cevabı.</summary>
    public const string NotShown = "Göstermedim";
}

public sealed record PaydaTouch(string Account, string Outcome, string Want, double AtMs, bool BankSeen = false, string Bank = "");

/// <summary>Payda'nın "yazıldı ama almadı → ENGELLE" uyarısı (functions/lib/musteri.js alimYokRiski).</summary>
public static class PaydaRisk
{
    public const string NoAccount = "Hesapsız";

    public sealed record Result(bool Warn, List<string> Accounts, string Reason);

    public static Result Evaluate(int count, int purchaseCount, IReadOnlyList<PaydaTouch> touches, int threshold)
    {
        var bought = count > 0 || purchaseCount > 0;
        static string Acc(PaydaTouch t) => t.Account.Length == 0 ? NoAccount : t.Account;
        var boughtAccounts = touches.Where(t => t.Outcome == "bought").Select(Acc).ToHashSet();
        var accounts = touches.Where(t => t.Outcome != "bought").Select(Acc).ToHashSet();
        accounts.ExceptWith(boughtAccounts);
        var sorted = accounts.OrderBy(a => a, StringComparer.Ordinal).ToList();
        var latest = touches.Where(t => t.Want.Length > 0).OrderByDescending(t => t.AtMs).FirstOrDefault();
        return new Result(!bought && threshold > 0 && sorted.Count >= threshold, sorted, latest?.Want ?? "");
    }
}

public enum ListStatusKind { Customer, TimeWaster, BlockSuggested, Blocked, Fraud, New }

/// <summary>Sohbet listesindeki/kartındaki kişinin Payda'ya göre durumu.</summary>
public sealed record PaydaListStatus(ListStatusKind Kind, int Count = 0)
{
    public string Label => Kind switch
    {
        ListStatusKind.Customer => $"Müşteri · {Count}",
        ListStatusKind.TimeWaster => "Boş yapıyor",
        ListStatusKind.BlockSuggested => "ENGELLE",
        ListStatusKind.Blocked => "Engelli",
        ListStatusKind.Fraud => "DOLANDIRICI",
        _ => "Yeni",
    };

    /// <summary>
    /// Listede son mesaj saati "14:02" gibiyse sohbet bugün; Payda'da bugün kayıt (satış/görüşme) yoksa "✎ doldurulmadı"
    /// işareti gösterilir (Mac'teki PaydaListStatus.needsEntry ile aynı).
    /// </summary>
    public static bool NeedsEntry(string? rowTime, double? lastRecordMs, DateTime? now = null)
    {
        if (rowTime is null || !System.Text.RegularExpressions.Regex.IsMatch(rowTime, @"^\d{1,2}[:.]\d{2}$")) return false;
        if (lastRecordMs is not { } last) return true;
        var today = (now ?? DateTime.Now).Date;
        return DateTimeOffset.FromUnixTimeMilliseconds((long)last).LocalDateTime.Date != today;
    }

    public static PaydaListStatus Classify(bool exists, int count, int purchaseCount, IReadOnlyList<PaydaTouch> touches,
        bool blocked, bool fraud, int threshold)
    {
        if (!exists) return new(ListStatusKind.New);
        if (fraud) return new(ListStatusKind.Fraud);
        if (blocked) return new(ListStatusKind.Blocked);
        if (count > 0 || purchaseCount > 0) return new(ListStatusKind.Customer, Math.Max(count, purchaseCount));
        var risk = PaydaRisk.Evaluate(count, purchaseCount, touches, threshold);
        if (risk.Warn) return new(ListStatusKind.BlockSuggested, risk.Accounts.Count);
        if (touches.Count > 0) return new(ListStatusKind.TimeWaster, risk.Accounts.Count);
        return new(ListStatusKind.New);
    }
}

/// <summary>Kartın "Geçmiş" satırları: her alım ve görüşmede hangi hesap, hangi banka.</summary>
public static class PaydaHistory
{
    public enum Kind { Purchase, Touch }

    public sealed record Line(Kind Kind, double AtMs, string Account, string Bank, string Detail)
    {
        public string BankText => Bank.Length > 0 ? Bank : Kind == Kind.Purchase ? "banka yazılmamış" : "banka görmedi";
    }

    public sealed record Purchase(double AtMs, string Account, string Bank, double Amount, string Currency);

    public static readonly Dictionary<string, string> OutcomeNames = new()
    {
        ["refused"] = "Almadı", ["negative"] = "Olumsuz", ["nofollow"] = "Dönmedi", ["bought"] = "Aldı",
    };

    public static List<Line> Lines(IEnumerable<Purchase> purchases, IEnumerable<PaydaTouch> touches, int limit = 5)
    {
        var bought = purchases.Select(p => new Line(Kind.Purchase, p.AtMs, p.Account.Length == 0 ? PaydaRisk.NoAccount : p.Account,
            p.Bank, AmountText(p.Amount, p.Currency)));
        var talked = touches.Select(t =>
        {
            var outcome = OutcomeNames.TryGetValue(t.Outcome, out var name) ? name : t.Outcome;
            var want = t.Want.Trim();
            return new Line(Kind.Touch, t.AtMs, t.Account.Length == 0 ? PaydaRisk.NoAccount : t.Account,
                t.BankSeen ? t.Bank : "", want.Length == 0 || want == "Belirtmedi" ? outcome : $"{outcome} · {want}");
        });
        return bought.Concat(talked).OrderByDescending(l => l.AtMs).Take(Math.Max(0, limit)).ToList();
    }

    public static string AmountText(double amount, string currency)
    {
        var text = Math.Round(amount) == amount
            ? ((long)amount).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        return currency.Length == 0 ? text : $"{text} {currency}";
    }
}

/// <summary>Payda'daki ortak hazır metin (shared/content.snippets).</summary>
public sealed record PaydaSnippet(string Category, string Title, string Body)
{
    public string Id => $"{Category}\u001F{Title}\u001F{(Body.Length > 64 ? Body[..64] : Body)}";

    public string DisplayTitle
    {
        get
        {
            var trimmed = Title.Trim();
            if (trimmed.Length > 0) return trimmed;
            var first = Body.Split('\n', '\r').FirstOrDefault(l => l.Length > 0) ?? "Metin";
            return first.Length > 40 ? first[..40] : first;
        }
    }
}

/// <summary>Sohbette yazılana göre öne çıkarılacak metinler: banka → IBAN, fiyat → fiyat listesi.</summary>
public static class PaydaSnippetMatcher
{
    static readonly string[] PriceWords = ["fiyat", "fiyatlar", "preis", "preise", "preisliste", "price", "prices", "liste"];

    public static List<PaydaSnippet> Suggestions(IReadOnlyList<PaydaSnippet> snippets, string typed, IEnumerable<string> banks, int limit = 3)
    {
        if (snippets.Count == 0 || string.IsNullOrEmpty(typed)) return [];
        var result = new List<PaydaSnippet>();
        var bank = BankDetector.LastBank(typed, banks);
        if (bank is not null)
        {
            var inTitle = snippets.Where(s => TextFolding.LastWordMatch(bank, s.Title) is not null).ToList();
            var inBody = snippets.Where(s => !inTitle.Contains(s) && TextFolding.LastWordMatch(bank, s.Body) is not null);
            result.AddRange(inTitle);
            result.AddRange(inBody);
        }
        var tail = typed.Length > 300 ? typed[^300..] : typed;
        if (PriceWords.Any(w => TextFolding.LastWordMatch(w, tail) is not null))
        {
            result.AddRange(snippets.Where(s => !result.Contains(s)
                && new[] { "fiyat", "preis", "price" }.Any(k => TextFolding.Fold(s.Title).Contains(k))).ToList());
        }
        return result.Take(limit).ToList();
    }
}

/// <summary>Hazır Yanıtlar'a aktarılan Payda metni için kısayol önerisi ("Ziraat IBAN" → "/ziraat").</summary>
public static class ReadyReplyShortcut
{
    public static string Suggest(string title, ISet<string> existing)
    {
        var words = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var ch in TextFolding.Fold(title) + " ")
        {
            if (char.IsLetterOrDigit(ch)) { current.Append(ch); continue; }
            if (current.Length > 0) words.Add(current.Length > 10 ? current.ToString()[..10] : current.ToString());
            current.Clear();
        }
        var candidates = new List<string>();
        if (words.Count > 0)
        {
            candidates.Add("/" + words[0]);
            if (words.Count > 1) candidates.Add("/" + words[0] + words[1]);
        }
        if (candidates.Count == 0) candidates.Add("/metin");
        var free = candidates.FirstOrDefault(c => !existing.Contains(c));
        if (free is not null) return free;
        var index = 2;
        while (existing.Contains($"{candidates[0]}{index}")) index++;
        return $"{candidates[0]}{index}";
    }
}

/// <summary>Payda hatırlatması (projects/{pid}/reminders/{rid}).</summary>
public sealed record PaydaReminder(string Id, string Note, double DueAtMs, string Phone, string Account, bool Done)
{
    public DateTimeOffset Due => DateTimeOffset.FromUnixTimeMilliseconds((long)DueAtMs);

    public bool BelongsTo(string? phone)
    {
        if (string.IsNullOrEmpty(phone) || Phone.Length == 0) return false;
        var mine = PaydaPhone.Canonical(Phone);
        return mine.Length > 0 && mine == PaydaPhone.Canonical(phone);
    }
}

public enum ReminderPreset { OneHour, ThreeHours, Tomorrow, TwoDays, OneWeek }

public static class ReminderPresets
{
    public static readonly ReminderPreset[] All =
        [ReminderPreset.OneHour, ReminderPreset.ThreeHours, ReminderPreset.Tomorrow, ReminderPreset.TwoDays, ReminderPreset.OneWeek];

    public static string Label(this ReminderPreset preset) => preset switch
    {
        ReminderPreset.OneHour => "1 saat",
        ReminderPreset.ThreeHours => "3 saat",
        ReminderPreset.Tomorrow => "Yarın",
        ReminderPreset.TwoDays => "2 gün",
        _ => "1 hafta",
    };

    public static DateTimeOffset Due(this ReminderPreset preset, DateTimeOffset now) => preset switch
    {
        ReminderPreset.OneHour => now.AddHours(1),
        ReminderPreset.ThreeHours => now.AddHours(3),
        ReminderPreset.Tomorrow => now.AddDays(1),
        ReminderPreset.TwoDays => now.AddDays(2),
        _ => now.AddDays(7),
    };

    /// <summary>Vakti gelmiş, kapanmamış ve henüz bildirilmemiş hatırlatmalar (her biri bir kez).</summary>
    public static List<PaydaReminder> DueNow(IEnumerable<PaydaReminder> reminders, DateTimeOffset now, ISet<string> notified)
    {
        var nowMs = now.ToUnixTimeMilliseconds();
        return reminders.Where(r => !r.Done && r.DueAtMs <= nowMs && !notified.Contains(r.Id)).OrderBy(r => r.DueAtMs).ToList();
    }
}

/// <summary>Bugün yazışılıp Payda'ya girilmemiş sohbetler (yalnız bu bilgisayarda, kullanıcının kendisi için).</summary>
public sealed class UnfilledChats
{
    public string Day { get; set; } = "";
    public Dictionary<string, double> Typed { get; set; } = new();
    public string? NotifiedDay { get; set; }

    public static string DayKey(DateTimeOffset now, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(now, zone).ToString("yyyy-MM-dd");

    public bool Roll(DateTimeOffset now, TimeZoneInfo zone)
    {
        var key = DayKey(now, zone);
        if (key == Day) return false;
        Day = key;
        Typed = new();
        return true;
    }

    public bool Record(string phone, DateTimeOffset now, TimeZoneInfo zone)
    {
        var changed = Roll(now, zone);
        var key = PaydaPhone.Canonical(phone);
        if (key.Length == 0 || Typed.ContainsKey(key)) return changed;
        Typed[key] = now.ToUnixTimeMilliseconds();
        return true;
    }

    public enum RecordKind { Unknown, None, At }

    public readonly record struct RecordState(RecordKind Kind, double Ms = 0)
    {
        public static readonly RecordState Unknown = new(RecordKind.Unknown);
        public static readonly RecordState None = new(RecordKind.None);
        public static RecordState At(double ms) => new(RecordKind.At, ms);
    }

    /// <summary>Payda'da bugün kaydı (satış/görüşme) olmayanlar. Durumu henüz okunmamış numara sayılmaz.</summary>
    public List<string> Unfilled(DateTimeOffset now, TimeZoneInfo zone, Func<string, RecordState> record)
    {
        if (Day != DayKey(now, zone)) return [];
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return Typed.Keys.OrderBy(k => k, StringComparer.Ordinal).Where(key =>
        {
            var state = record(key);
            return state.Kind switch
            {
                RecordKind.Unknown => false,
                RecordKind.None => true,
                _ => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds((long)state.Ms), zone).Date != today,
            };
        }).ToList();
    }

    /// <summary>Gün sonu bildirimi zamanı geldi mi (bugün için bir kez)?</summary>
    public bool ShouldNotify(DateTimeOffset now, int hour, int minute, TimeZoneInfo zone)
    {
        var key = DayKey(now, zone);
        if (NotifiedDay == key || Day != key) return false;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        return (local.Hour, local.Minute).CompareTo((hour, minute)) >= 0;
    }
}

/// <summary>Seslendirmede hesaba göre ses: elle seçim > adı hesapla eşleşen > tek ses varsa o.</summary>
public static class VoiceAliasPicker
{
    public static string? Pick(string? account, IReadOnlyList<string> aliases, string? overrideAlias)
    {
        if (overrideAlias is not null)
        {
            var hit = aliases.FirstOrDefault(a => TextFolding.Fold(a) == TextFolding.Fold(overrideAlias));
            if (hit is not null) return hit;
        }
        if (!string.IsNullOrEmpty(account))
        {
            var folded = TextFolding.Fold(account);
            var exact = aliases.FirstOrDefault(a => TextFolding.Fold(a) == folded);
            if (exact is not null) return exact;
            var partial = aliases.FirstOrDefault(a => TextFolding.LastWordMatch(account, a) is not null
                                                     || TextFolding.LastWordMatch(a, account) is not null);
            if (partial is not null) return partial;
        }
        return aliases.Count == 1 ? aliases[0] : null;
    }
}
