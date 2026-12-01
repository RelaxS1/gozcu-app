namespace Gozcu.Core;

/// <summary>Gözcü'nün doldurduğu bir alan: değer + nereden geldiği (formda gösterilir).</summary>
public sealed record DraftField(string Value, string Source);

/// <summary>Bir sohbet için YALNIZ kullanıcının kendi yazdıklarından toplanan ipuçları (bellekte; diske yazılmaz).</summary>
public sealed class ChatSaleContext
{
    public const int Limit = 1_500;
    public string Conversation { get; }
    public string TypedTail { get; internal set; } = "";
    public List<string> UsedReplyTitles { get; } = [];
    public List<string> UsedReplyContents { get; } = [];
    public DateTimeOffset UpdatedAt { get; internal set; }

    public ChatSaleContext(string conversation, DateTimeOffset updatedAt)
    {
        Conversation = conversation;
        UpdatedAt = updatedAt;
    }
}

public sealed class ChatContextTracker
{
    readonly Dictionary<string, ChatSaleContext> contexts = new();
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromHours(6);

    public void RecordTyped(string text, string conversation, DateTimeOffset? at = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var now = at ?? DateTimeOffset.Now;
        if (!contexts.TryGetValue(conversation, out var context))
            contexts[conversation] = context = new ChatSaleContext(conversation, now);
        if (text == "\b")
        {
            if (context.TypedTail.Length > 0) context.TypedTail = context.TypedTail[..^1];
        }
        else
        {
            context.TypedTail += text;
            if (context.TypedTail.Length > ChatSaleContext.Limit) context.TypedTail = context.TypedTail[^ChatSaleContext.Limit..];
        }
        context.UpdatedAt = now;
        Purge(now);
    }

    public void RecordReply(string title, string content, string conversation, DateTimeOffset? at = null)
    {
        var now = at ?? DateTimeOffset.Now;
        if (!contexts.TryGetValue(conversation, out var context))
            contexts[conversation] = context = new ChatSaleContext(conversation, now);
        context.UsedReplyTitles.Add(title);
        context.UsedReplyContents.Add(content);
        if (context.UsedReplyTitles.Count > 30)
        {
            context.UsedReplyTitles.RemoveAt(0);
            context.UsedReplyContents.RemoveAt(0);
        }
        RecordTyped(content, conversation, now);
    }

    public ChatSaleContext? Context(string conversation) => contexts.GetValueOrDefault(conversation);
    public void Clear(string conversation) => contexts.Remove(conversation);

    void Purge(DateTimeOffset now)
    {
        foreach (var key in contexts.Where(kv => now - kv.Value.UpdatedAt > MaxAge).Select(kv => kv.Key).ToList()) contexts.Remove(key);
    }
}

/// <summary>Satış formu taslağı. Kayıt YALNIZ kullanıcı onaylayınca gider.</summary>
public sealed class SaleDraft
{
    public DraftField? Phone { get; set; }
    public DraftField? Account { get; set; }
    public DraftField? Bank { get; set; }
    public DraftField? Amount { get; set; }
    public DraftField? Currency { get; set; }
    public DraftField? Category { get; set; }
    public DraftField? Tone { get; set; }
    public DraftField PriceList { get; set; } = new(PaydaProjectConfig.NotShown, "Bu sohbette fiyat listesi kullanılmadı");
}

public static class SaleDraftBuilder
{
    public static SaleDraft Build(string? phone, ChatSaleContext? context, PaydaProjectConfig project, string? mappedAccount, string? lastTone)
    {
        var typed = context?.TypedTail ?? "";
        var draft = new SaleDraft();
        if (phone is not null) draft.Phone = new(phone, "Sohbet başlığı");

        if (mappedAccount is not null && project.Accounts.Contains(mappedAccount))
            draft.Account = new(mappedAccount, "Açık sohbet uygulamasının hesabı");
        else if (project.Accounts.Count == 1)
            draft.Account = new(project.Accounts[0], "Projede tek hesap");

        var bank = BankDetector.LastBank(typed, project.Banks);
        if (bank is not null) draft.Bank = new(bank, $"Bu sohbette “{bank}” yazdın");
        else if (project.Banks.Count == 1) draft.Bank = new(project.Banks[0], "Projede tek banka");

        var price = PriceDetector.LastPrice(typed);
        if (price is not null)
        {
            draft.Amount = new(Format(price.Amount), $"Bu sohbette yazdığın son fiyat: “{price.Evidence}”");
            draft.Currency = new(price.Currency, $"“{price.Evidence}”");
        }

        if (context is not null)
        {
            for (var i = context.UsedReplyTitles.Count - 1; i >= 0; i--)
            {
                var title = context.UsedReplyTitles[i];
                var listTitle = project.PriceListTitles.FirstOrDefault(t => TextFolding.Fold(t) == TextFolding.Fold(title));
                if (listTitle is null) continue;
                draft.PriceList = new(listTitle, $"Bu sohbette “{title}” yanıtını kullandın");
                if (price is not null)
                {
                    var category = CategoryGuesser.Guess(price, context.UsedReplyContents[i], project.SaleCategories);
                    if (category is not null) draft.Category = new(category, $"Fiyat listesinde {draft.Amount?.Value} satırından tahmin");
                }
                break;
            }
            if (draft.Category is null && price is not null)
            {
                for (var i = context.UsedReplyContents.Count - 1; i >= 0; i--)
                {
                    var category = CategoryGuesser.Guess(price, context.UsedReplyContents[i], project.SaleCategories);
                    if (category is null) continue;
                    draft.Category = new(category, $"Kullandığın yanıtta {draft.Amount?.Value} satırından tahmin");
                    break;
                }
            }
        }

        if (lastTone is not null && project.Tones.Contains(lastTone)) draft.Tone = new(lastTone, "Bu hesapta son seçtiğin");
        else if (project.Tones.Count > 0) draft.Tone = new(project.Tones[0], "Varsayılan");
        return draft;
    }

    public static string Format(double amount) => Math.Round(amount) == amount
        ? ((long)amount).ToString(System.Globalization.CultureInfo.InvariantCulture)
        : amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
