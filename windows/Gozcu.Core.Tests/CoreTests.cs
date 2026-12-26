using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

public class PhoneTests
{
    [Fact] public void TurkishSpellingsCollapseToOneKey()
    {
        Assert.Equal("5551112233", PaydaPhone.Canonical("0555 111 22 33"));
        Assert.Equal("5551112233", PaydaPhone.Canonical("+90 555 111 22 33"));
        Assert.Equal("5551112233", PaydaPhone.Canonical("905551112233"));
    }

    [Fact] public void ForeignNumberKeepsCountryCode() => Assert.Equal("41761234567", PaydaPhone.Canonical("+41 76 123 45 67"));

    [Fact] public void LookupTriesZeroZeroForm() =>
        Assert.Equal(new[] { "41791234567", "0041791234567" }, PaydaPhone.LookupCandidates("+41 79 123 45 67"));

    [Fact] public void DetectsHeaderNumbersOnly()
    {
        Assert.Equal("+41791234567", PaydaPhone.Detect("‪+41 79 123 45 67‬"));
        Assert.Null(PaydaPhone.Detect("Anna"));
        Assert.Null(PaydaPhone.Detect("12:45"));
        Assert.Null(PaydaPhone.Detect("41+79 123 45 67"));
    }

    [Fact] public void HeaderSubjectDropsStatus() => Assert.Equal("+41 79 123 45 67", ChatHeader.Subject("‎+41 79 123 45 67, çevrimiçi"));

    // Payda tests/guvenlik.mjs "28b" ile aynı örnekler: sunucu ile Gözcü aynı kartı bulmalı.
    [Theory]
    [InlineData("@AliVeli", "@AliVeli", "@aliveli")]
    [InlineData(" @ali_veli99 ", "@ali_veli99", "@ali_veli99")]
    [InlineData("t.me/AliVeli", "@AliVeli", "@aliveli")]
    [InlineData("https://t.me/AliVeli?text=merhaba", "@AliVeli", "@aliveli")]
    [InlineData("https://telegram.me/AliVeli/", "@AliVeli", "@aliveli")]
    [InlineData("t.me/+41791234567", "+41791234567", "41791234567")]
    [InlineData("@abc", "", "")]
    [InlineData("@ali veli", "", "")]
    [InlineData("@../../users", "", "")]
    [InlineData("@9ali", "", "")]
    [InlineData("aliveli", "", "")]
    [InlineData("+41 79 123 45 67", "+41791234567", "41791234567")]
    public void TelegramUsernameIsOneCustomerKey(string raw, string normalized, string canonical)
    {
        Assert.Equal(normalized, PaydaPhone.Normalize(raw));
        Assert.Equal(canonical, PaydaPhone.Canonical(raw));
    }

    [Fact] public void TypedBareNameIsAccepted()
    {
        Assert.Equal("@AliVeli", PaydaPhone.NormalizeTyped("AliVeli"));
        Assert.Equal("+41791234567", PaydaPhone.NormalizeTyped("+41 79 123 45 67"));
        Assert.Equal("", PaydaPhone.NormalizeTyped("ali veli"));
        Assert.Equal("", PaydaPhone.NormalizeTyped("  "));
    }

    [Fact] public void UsernameLookupAndMask()
    {
        Assert.Equal(new[] { "@aliveli" }, PaydaPhone.LookupCandidates("@AliVeli"));
        Assert.Equal("@…li", PaydaPhone.Mask("@AliVeli"));
        Assert.Null(PaydaPhone.Detect("@AliVeli"));
    }

    [Theory]
    [InlineData("https://web.telegram.org/k/#@AliVeli", "@AliVeli", null)]
    [InlineData("https://web.telegram.org/k/#@ali_veli_99", "@ali_veli_99", null)]
    [InlineData("https://web.telegram.org/k/#123456789", null, "123456789")]
    [InlineData("https://web.telegram.org/a/#123456789", null, "123456789")]
    [InlineData("https://web.telegram.org/a/#-1001234567890_12", null, "-1001234567890")]
    [InlineData("https://web.telegram.org/k/", null, null)]
    public void TelegramWebAddressNamesTheOpenPerson(string url, string? username, string? peer)
    {
        var web = TelegramWeb.FromUrl(url)!;
        Assert.Equal(username, web.Username);
        Assert.Equal(peer, web.PeerId);
    }

    [Theory]
    [InlineData("https://web.whatsapp.com/")]
    [InlineData("https://web.telegram.org.example.com/k/#@AliVeli")]
    [InlineData("http://web.telegram.org/k/#@AliVeli")]
    [InlineData("")]
    [InlineData(null)]
    public void OtherPagesAreNotTelegram(string? url) => Assert.Null(TelegramWeb.FromUrl(url));

    [Theory]
    [InlineData("https://web.telegram.org/k/#4101", true)]
    [InlineData("https://web.telegram.org/a/#4101", false)]
    [InlineData("https://example.com/k/#4101", false)]
    [InlineData(null, false)]
    public void OnlyTheKVersionPutsTheUsernameInTheAddress(string? url, bool k) => Assert.Equal(k, TelegramWeb.IsK(url));

    [Theory]
    [InlineData("https://web.telegram.org/k/#4242", "row chatlist-chat gozcu-tg-4242-@Ali_Veli active", "@Ali_Veli", true)]
    [InlineData("https://web.telegram.org/k/#4242", "row gozcu-tg-4242-yok", null, true)]
    [InlineData("https://web.telegram.org/k/#4242", "row gozcu-tg-777-@baska_kisi", null, false)]
    [InlineData("https://web.telegram.org/a/#4242", null, null, false)]
    public void TelegramListRowNamesThePerson(string url, string? classes, string? username, bool isChecked) =>
        Assert.Equal(new TelegramListMark("4242", username, isChecked), TelegramListMark.From(url, classes));

    [Theory]
    [InlineData("https://web.telegram.org/k/#-4242")]
    [InlineData("https://web.telegram.org/k/#777000")]
    [InlineData("https://web.telegram.org/k/")]
    [InlineData("https://web.whatsapp.com/#4242")]
    [InlineData(null)]
    public void GroupsAndOtherLinksAreNotPeople(string? url) => Assert.Null(TelegramListMark.From(url, "row"));

    [Fact] public void PersonWithoutUsernameIsKnownByTelegramId()
    {
        const string key = "@tg__4242";
        Assert.Equal(key, TelegramId.Key("4242"));
        foreach (var other in new[] { null, "", "-4242", "777000", "12", "42x42" }) Assert.Null(TelegramId.Key(other));
        Assert.Equal("4242", TelegramId.PeerOf(key));
        foreach (var other in new[] { null, "@Ali_Veli", "+41791234567", "@tg__", "@tg__ali" }) Assert.Null(TelegramId.PeerOf(other));
        Assert.Equal("Telegram #4242", TelegramId.Display(key));
        Assert.Equal("@Ali_Veli", TelegramId.Display("@Ali_Veli"));
        // Payda sunucusunun kuralı (core.js kullaniciAdi/canonPhone) anahtarı olduğu gibi kabul eder.
        Assert.Equal(key, PaydaPhone.Normalize(key));
        Assert.Equal(key, PaydaPhone.NormalizeTyped(key));
        Assert.Equal(key, PaydaPhone.Canonical(key));
        Assert.Equal(key, new TelegramListMark("4242", null, true).Key);
        Assert.Null(new TelegramListMark("4242", null, false).Key);
        Assert.Equal("@ali", new TelegramListMark("4242", "@ali", true).Key);
        // Elle yazılan numara kimliğin yerine geçer ve öyle kalır; profilde ad görülürse ad geçer.
        Assert.Equal("+41791234567", ChatMemory.Learn(key, "+41791234567", unique: true, typed: true));
        Assert.Equal(("+41791234567", true), ChatMemory.Resolve("+41791234567", key));
        Assert.Equal("@Ali_Veli", ChatMemory.Learn(key, "@Ali_Veli", unique: true, typed: false));
    }

    [Fact] public void ChatListPersonRules()
    {
        Assert.Equal(new ChatListPerson("@anna", false), ChatListPerson.Resolve("@anna", null, true));
        Assert.Equal(new ChatListPerson("@anna", false), ChatListPerson.Resolve("", "@anna", false));
        Assert.Equal(new ChatListPerson("+41791234567", false), ChatListPerson.Resolve("@anna", "+41791234567", true));
        Assert.Equal(new ChatListPerson(null, true), ChatListPerson.Resolve("", null, true));
        Assert.Equal(new ChatListPerson(null, false), ChatListPerson.Resolve("", "", false));
        Assert.Equal(["Mia"], ChatListPerson.UniqueNames(["Anna", "Mia", "Anna", ""]));
        Assert.Equal("Anna Müller", ChatListPerson.DesktopRowName("Anna Müller, Premium, 3 okunmamış mesaj, Merhaba"));
        Assert.Equal("9:12", TelegramListMark.Clock("9:12 PM"));
        Assert.Equal("14:02", TelegramListMark.Clock("14:02"));
        Assert.Null(TelegramListMark.Clock("Pzt"));
        Assert.Null(TelegramListMark.Clock("14:02 oke"));
    }

    [Fact] public void ChatMemoryRules()
    {
        Assert.Equal(("@anna", true), ChatMemory.Resolve("@anna", null));
        Assert.Equal((null, false), ChatMemory.Resolve("", null));
        Assert.Equal(("+41791234567", true), ChatMemory.Resolve("+41791234567", "@anna"));
        Assert.Equal(("@yeni", false), ChatMemory.Resolve("@eski", "@yeni"));
        Assert.Equal("", ChatMemory.Learn("@anna_one", "@anna_two", unique: false, typed: true));
        Assert.Equal("", ChatMemory.Learn("", "@anna", unique: false, typed: true));
        Assert.Equal("@anna", ChatMemory.Learn(null, "@anna", unique: false, typed: true));
        Assert.Equal("@dogru", ChatMemory.Learn("@yanlis", "@dogru", unique: true, typed: true));
        Assert.Equal("+41791234567", ChatMemory.Learn("+41791234567", "@anna", unique: true, typed: false));
    }

    [Fact] public void ProfileRowNeedsItsLabel()
    {
        Assert.Equal("@AliVeli", TelegramWeb.FromProfileRow("@AliVeli Username"));
        Assert.Equal("@AliVeli", TelegramWeb.FromProfileRow("@AliVeli Kullanıcı adı"));
        Assert.Null(TelegramWeb.FromProfileRow("@AliVeli yazdı mı?"));
        Assert.Null(TelegramWeb.FromProfileRow("@AliVeli"));
    }

    [Fact] public void MaskShowsLastFour() => Assert.Equal("…4567", PaydaPhone.Mask("+41 79 123 45 67"));
}

public class DetectorTests
{
    [Fact] public void FoldsTurkish() => Assert.Equal("is bankasi", TextFolding.Fold("İş Bankası"));

    [Fact] public void LastBankWins() =>
        Assert.Equal("Akbank", BankDetector.LastBank("ziraat olmazsa akbank'a at", ["Ziraat", "Akbank"]));

    [Fact] public void BankMatchesWholeWordsOnly() => Assert.Null(BankDetector.LastBank("akbankası", ["Akbank"]));

    [Theory]
    [InlineData("ok 70.- auf akbank", 70, "CHF")]
    [InlineData("55 CHF", 55, "CHF")]
    [InlineData("€ 49,50 bitte", 49.5, "EUR")]
    [InlineData("1.250 TL", 1250, "TL")]
    [InlineData("$20", 20, "USD")]
    public void Prices(string text, double amount, string currency)
    {
        var price = PriceDetector.LastPrice(text);
        Assert.NotNull(price);
        Assert.Equal(amount, price!.Amount);
        Assert.Equal(currency, price.Currency);
    }

    [Fact] public void BareNumberIsNotAPrice() => Assert.Null(PriceDetector.LastPrice("ich bin 25 jahre alt"));

    [Fact] public void LastPriceWins() => Assert.Equal(70, PriceDetector.LastPrice("50.- oder 70.-")!.Amount);

    [Fact] public void CategoryFromPriceListLine()
    {
        var list = "6 videos und 10 bilder 50.-\nSexchat 30min 55.-\nDominachat 30min 60.-";
        var categories = new[] { "Sexchat", "Video", "Fotoğraf", "Dominachat" };
        Assert.Equal("Sexchat", CategoryGuesser.Guess(new DetectedPrice(55, "CHF", "55.-"), list, categories));
        Assert.Equal("Dominachat", CategoryGuesser.Guess(new DetectedPrice(60, "CHF", "60.-"), list, categories));
        Assert.Equal("Video", CategoryGuesser.Guess(new DetectedPrice(50, "CHF", "50.-"), list, categories));
    }
}

public class DraftTests
{
    static readonly PaydaProjectConfig Project = new("p", "Demo", ["Lara", "Mia"], ["Ziraat", "Akbank"],
        ["Sexchat", "Video", "Fotoğraf"], ["Samimi", "Resmi"], ["Fiyat listesi 2026"]);

    [Fact] public void DraftComesFromOwnTyping()
    {
        var tracker = new ChatContextTracker();
        tracker.RecordReply("Fiyat listesi 2026", "Sexchat 30min 55.-\n12 videos 70.-", "c1");
        tracker.RecordTyped("ok 70.- auf akbank", "c1");
        var draft = SaleDraftBuilder.Build("+41791234567", tracker.Context("c1"), Project, "Mia", null);
        Assert.Equal("Mia", draft.Account!.Value);
        Assert.Equal("Akbank", draft.Bank!.Value);
        Assert.Equal("70", draft.Amount!.Value);
        Assert.Equal("CHF", draft.Currency!.Value);
        Assert.Equal("Video", draft.Category!.Value);
        Assert.Equal("Fiyat listesi 2026", draft.PriceList.Value);
        Assert.Equal("Samimi", draft.Tone!.Value);
    }

    [Fact] public void NoTypingMeansNotShownPriceList()
    {
        var draft = SaleDraftBuilder.Build(null, null, Project, null, null);
        Assert.Equal(PaydaProjectConfig.NotShown, draft.PriceList.Value);
        Assert.Null(draft.Amount);
        Assert.Null(draft.Account);
    }

    [Fact] public void BackspaceEditsTail()
    {
        var tracker = new ChatContextTracker();
        tracker.RecordTyped("abc", "c");
        tracker.RecordTyped("\b", "c");
        Assert.Equal("ab", tracker.Context("c")!.TypedTail);
    }

    // Payda aynası (sahip 2026-12-07): seçenekler yalnız Payda'nın "Tür" listesinden; alan/almayan ayrı yerde (Mac ile aynı).
    static readonly string[] PaydaTypes = ["Sexchat", "Kamera", "Fotograf", "Buluşma", "Tek kullanımlık", " sexchat ", "Bahşiş"];

    [Fact] public void SaleOptionsMirrorPaydaWithoutRequests()
    {
        var sale = PaydaCategories.SaleOptions(PaydaTypes);
        Assert.Equal(new[] { "Sexchat", "Fotograf", "Tek kullanımlık", "Bahşiş" }, sale);
        Assert.DoesNotContain("Video", sale);
        Assert.Equal(new[] { "Kamera" }, PaydaCategories.SaleOptions(["Kamera"]));
        Assert.Empty(PaydaCategories.SaleOptions([]));
    }

    [Fact] public void TouchOptionsMirrorPaydaRequestsFirst()
    {
        var options = PaydaCategories.TouchOptions(PaydaTypes);
        Assert.Equal(new[] { "Kamera", "Buluşma", "Sexchat", "Fotograf", "Tek kullanımlık", "Bahşiş" }, options.Select(o => o.Label));
        Assert.Equal(new[] { "goruntulu", "bulusma", "sohbet", "foto", "", "" }, options.Select(o => o.Code));
        Assert.All(options, o => Assert.Contains(o.Id, PaydaTypes));
        var codes = PaydaCategories.TouchOptions([]);
        Assert.Equal(12, codes.Count);
        Assert.Equal("kod:foto", codes[0].Id);
    }

    [Fact] public void QuickTouchWritesPaydaButtonText()
    {
        Assert.Equal("cam istiyor · dümdüz konuşuldu", PaydaCategories.QuickWant("goruntulu"));
        Assert.Equal("buluşma istiyor", PaydaCategories.QuickWant("bulusma"));
        Assert.Equal(new[] { "Sohbet", "Video", "Resim" }, PaydaProjectConfig.DefaultSaleCategories);
        Assert.Equal(new[] { "Samimi", "Resmi", "Arkadaşça" }, PaydaProjectConfig.DefaultTones);
    }

    [Fact] public void AccountMatchesFerdiumService()
    {
        Assert.Equal("Mia", PaydaAccountMatch.Match("mia", ["Lara", "Mia"]));
        Assert.Equal("Lara", PaydaAccountMatch.Match("WhatsApp Lara", ["Lara", "Mia"]));
        Assert.Null(PaydaAccountMatch.Match("", ["Lara"]));
    }
}

public class StatusAndHistoryTests
{
    static readonly PaydaTouch Refused = new("Lara", "refused", "Cam istiyor", 1);

    [Fact] public void ListStatus()
    {
        Assert.Equal(ListStatusKind.New, PaydaListStatus.Classify(false, 0, 0, [], false, false, 4).Kind);
        Assert.Equal(new PaydaListStatus(ListStatusKind.Customer, 3), PaydaListStatus.Classify(true, 3, 3, [Refused], false, false, 4));
        Assert.Equal(ListStatusKind.TimeWaster, PaydaListStatus.Classify(true, 0, 0, [Refused], false, false, 4).Kind);
        Assert.Equal(ListStatusKind.BlockSuggested, PaydaListStatus.Classify(true, 0, 0, [Refused], false, false, 1).Kind);
        Assert.Equal(ListStatusKind.Blocked, PaydaListStatus.Classify(true, 5, 5, [], true, false, 4).Kind);
        Assert.Equal(ListStatusKind.Fraud, PaydaListStatus.Classify(true, 5, 5, [], true, true, 4).Kind);
        Assert.Equal("DOLANDIRICI", new PaydaListStatus(ListStatusKind.Fraud).Label);
    }

    [Fact] public void HistoryShowsAccountAndBank()
    {
        var lines = PaydaHistory.Lines(
            [new(3_000, "Mia", "Ziraat", 120, "CHF"), new(1_000, "", "", 49.5, "TL")],
            [new("Lara", "refused", "Cam istiyor", 2_000, true, "Akbank"), new("Lara", "nofollow", "Belirtmedi", 4_000)], 3);
        Assert.Equal(new[] { 4_000d, 3_000d, 2_000d }, lines.Select(l => l.AtMs));
        Assert.Equal(("Mia", "Ziraat", "120 CHF"), (lines[1].Account, lines[1].BankText, lines[1].Detail));
        Assert.Equal(("Akbank", "Almadı · Cam istiyor"), (lines[2].BankText, lines[2].Detail));
        Assert.Equal(("banka görmedi", "Dönmedi"), (lines[0].BankText, lines[0].Detail));
        var old = PaydaHistory.Lines([new(1, "", "", 49.5, "TL")], []);
        Assert.Equal((PaydaRisk.NoAccount, "banka yazılmamış", "49.50 TL"), (old[0].Account, old[0].BankText, old[0].Detail));
    }

    [Fact] public void CustomerParsesFraudAndHistory()
    {
        var fields = new Dictionary<string, object?>
        {
            ["count"] = 1L, ["totalTry"] = 2530.0, ["blocked"] = true, ["fraud"] = true, ["blockNote"] = "sahte dekont",
            ["purchases"] = new List<object?> { new Dictionary<string, object?> { ["atMs"] = 5L, ["acc"] = "Lara", ["bank"] = "Ziraat", ["amount"] = 55L, ["cur"] = "CHF" } },
            ["touches"] = new List<object?> { new Dictionary<string, object?> { ["atMs"] = 9L, ["acc"] = "Mia", ["outcome"] = "refused", ["want"] = "video", ["bankSeen"] = true, ["bank"] = "Akbank" } },
        };
        var customer = new PaydaCustomer("41791234567", fields);
        Assert.True(customer.Fraud && customer.Blocked);
        Assert.Equal(ListStatusKind.Fraud, customer.Status(4).Kind);
        var history = customer.History();
        Assert.Equal(("Mia", "Akbank"), (history[0].Account, history[0].BankText));
        Assert.Equal(("Lara", "Ziraat", "55 CHF"), (history[1].Account, history[1].BankText, history[1].Detail));
        Assert.Equal(9d, customer.LastRecordMs);
    }

    [Fact] public void RiskNeedsThresholdDistinctAccounts()
    {
        var touches = new[] { new PaydaTouch("A", "refused", "x", 1), new PaydaTouch("B", "refused", "son istek", 2) };
        var risk = PaydaRisk.Evaluate(0, 0, touches, 2);
        Assert.True(risk.Warn);
        Assert.Equal("son istek", risk.Reason);
        Assert.False(PaydaRisk.Evaluate(1, 0, touches, 2).Warn);
    }
}

public class SnippetReminderVoiceTests
{
    static readonly List<PaydaSnippet> Snippets =
    [
        new("Bankalar", "Ziraat IBAN", "Ziraat Bankası · TR00"),
        new("Bankalar", "Akbank IBAN", "Akbank · TR11"),
        new("Fiyatlar", "Fiyat listesi 2026", "6 videos 50.-"),
    ];

    [Fact] public void BankTypedSuggestsItsIban() =>
        Assert.Equal("Akbank IBAN", PaydaSnippetMatcher.Suggestions(Snippets, "zahlung bitte auf akbank", ["Ziraat", "Akbank"]).Single().Title);

    [Fact] public void PriceWordSuggestsPriceList() =>
        Assert.Equal("Fiyat listesi 2026", PaydaSnippetMatcher.Suggestions(Snippets, "schick mir die preise", ["Ziraat"]).Single().Title);

    [Fact] public void NothingTypedNothingSuggested() => Assert.Empty(PaydaSnippetMatcher.Suggestions(Snippets, "", ["Ziraat"]));

    [Fact] public void ShortcutSuggestion()
    {
        Assert.Equal("/ziraat", ReadyReplyShortcut.Suggest("Ziraat IBAN", new HashSet<string>()));
        Assert.Equal("/ziraatiban", ReadyReplyShortcut.Suggest("Ziraat IBAN", new HashSet<string> { "/ziraat" }));
        Assert.Equal("/ziraat2", ReadyReplyShortcut.Suggest("Ziraat IBAN", new HashSet<string> { "/ziraat", "/ziraatiban" }));
        Assert.Equal("/metin", ReadyReplyShortcut.Suggest("!!", new HashSet<string>()));
        Assert.Equal("/fiyat", ReadyReplyShortcut.Suggest("Fiyat listesi 2026", new HashSet<string>()));
    }

    [Fact] public void ReminderDueOnceAndBelongsToChat()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(10_000);
        var reminders = new[]
        {
            new PaydaReminder("a", "x", 5_000, "+41 79 123 45 67", "Mia", false),
            new PaydaReminder("b", "y", 50_000, "", "", false),
            new PaydaReminder("c", "z", 1_000, "", "", true),
        };
        Assert.Equal(new[] { "a" }, ReminderPresets.DueNow(reminders, now, new HashSet<string>()).Select(r => r.Id));
        Assert.Empty(ReminderPresets.DueNow(reminders, now, new HashSet<string> { "a" }));
        Assert.True(reminders[0].BelongsTo("0041791234567") || reminders[0].BelongsTo("+41791234567"));
        Assert.False(reminders[1].BelongsTo("+41791234567"));
        Assert.Equal(now.AddDays(1), ReminderPreset.Tomorrow.Due(now));
        Assert.Equal("1 hafta", ReminderPreset.OneWeek.Label());
    }

    [Fact] public void UnfilledCountsOnlyChatsWithoutTodaysRecord()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Turkey Standard Time" : "Europe/Istanbul");
        var now = new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.FromHours(3));
        var chats = new UnfilledChats();
        chats.Record("+41790000001", now, zone);
        chats.Record("+41790000002", now, zone);
        chats.Record("+41790000003", now, zone);
        var today = now.AddHours(-2).ToUnixTimeMilliseconds();
        var unfilled = chats.Unfilled(now, zone, key => key switch
        {
            "41790000001" => UnfilledChats.RecordState.None,
            "41790000002" => UnfilledChats.RecordState.At(today),
            _ => UnfilledChats.RecordState.Unknown,
        });
        Assert.Equal(new[] { "41790000001" }, unfilled);
        Assert.False(chats.ShouldNotify(now, 23, 30, zone));
        Assert.True(chats.ShouldNotify(now.AddHours(3).AddMinutes(30), 23, 30, zone));
        chats.NotifiedDay = UnfilledChats.DayKey(now, zone);
        Assert.False(chats.ShouldNotify(now.AddHours(3).AddMinutes(30), 23, 30, zone));
        Assert.True(chats.Roll(now.AddDays(1), zone));
        Assert.Empty(chats.Typed);
    }

    [Fact] public void VoicePick()
    {
        Assert.Equal("Sarah", VoiceAliasPicker.Pick("Mia", ["Sarah"], null));
        Assert.Equal("Mia Ses", VoiceAliasPicker.Pick("Mia", ["Lara", "Mia Ses"], null));
        Assert.Equal("Lara", VoiceAliasPicker.Pick("Lara", ["Lara", "Mia"], null));
        Assert.Equal("Mia", VoiceAliasPicker.Pick("Lara", ["Lara", "Mia"], "mia"));
        Assert.Null(VoiceAliasPicker.Pick("Zoe", ["Lara", "Mia"], null));
    }
}

public class ReadyReplyTests
{
    static ReadyReply R(string abbreviation, string content) => new() { Abbreviation = abbreviation, Content = content };

    [Fact] public void ExpandsOnLastCharacter() =>
        Assert.Equal("merhaba Ziraat TR00 ", ReplyMatcher.Simulate("merhaba /zir ", [R("/zir", "Ziraat TR00")]));

    [Fact] public void DoesNotFireInsideWord() => Assert.Equal("a/zir", ReplyMatcher.Simulate("a/zir", [R("/zir", "X")]));

    [Fact] public void PrefixShortcutWaitsForBoundary()
    {
        ReadyReply[] replies = [R("/kap", "KISA"), R("/kapat", "UZUN")];
        Assert.Equal("KISA.", ReplyMatcher.Simulate("/kap.", replies));
        Assert.Equal("UZUN", ReplyMatcher.Simulate("/kapat", replies));
    }

    [Fact] public void BackspaceCancels() => Assert.Equal("/zi", ReplyMatcher.Simulate("/zix\b\b\bzi", [R("/zir", "X")]));

    [Fact] public void LibraryValidationAndAllOrNothingImport()
    {
        var library = new ReadyReplyLibrary();
        library.Replies.Add(R("/ziraat", "Ziraat TR00"));
        Assert.Equal(ReadyReplyIssueKind.Duplicate, library.Issue(R("/ziraat", "x"))!.Kind);
        Assert.Equal(ReadyReplyIssueKind.TooShort, library.Issue(R("/", "x"))!.Kind);
        Assert.Equal(ReadyReplyIssueKind.WhitespaceInAbbreviation, library.Issue(R("/a b", "x"))!.Kind);
        var failed = library.Import([("Akbank", "/akbank", "Akbank TR11"), ("Fiyat", "", "liste")]);
        Assert.Null(failed[0]);
        Assert.Equal(ReadyReplyIssueKind.EmptyAbbreviation, failed[1]!.Kind);
        Assert.Single(library.Replies);
        var ok = library.Import([("Akbank", "/akbank", "Akbank TR11"), ("Fiyat", "/fiyat", "liste")]);
        Assert.All(ok, Assert.Null);
        Assert.Equal(3, library.Replies.Count);
        Assert.NotNull(library.Existing("  Akbank TR11 "));
    }

    static List<PaydaSnippet> Bank(string body, string title = "Almancı Revolut") => [new("Banka Bilgileri", title, body), new("Fiyat Listesi", "Fiyat Listesi", "10.-")];

    [Fact] public void ImportedReplyFollowsPayda()
    {
        var library = new ReadyReplyLibrary();
        library.Import([("Almancı Revolut", "/alm", "eski IBAN")]);
        Assert.Empty(library.SyncWithPayda(Bank("eski IBAN"), out var linked));
        Assert.True(linked);
        Assert.Single(library.SyncWithPayda(Bank("yeni IBAN"), out _));
        Assert.Equal("yeni IBAN", library.Replies[0].Content);
        Assert.Equal("/alm", library.Replies[0].Abbreviation);
        Assert.Empty(library.SyncWithPayda(Bank("yeni IBAN"), out linked));
        Assert.False(linked);
        // Başlık değişirse de izlenir.
        library.SyncWithPayda(Bank("yeni IBAN", "Revolut"), out _);
        Assert.Single(library.SyncWithPayda(Bank("üçüncü IBAN", "Revolut"), out _));
        Assert.Equal("üçüncü IBAN", library.Replies[0].Content);
        Assert.Equal("Revolut", library.Replies[0].Label);
        // Payda'da silinen metnin yanıtı kalır; okunamayan (boş) liste hiçbir şeyi değiştirmez.
        Assert.Empty(library.SyncWithPayda([new("Diğer", "Başka", "x")], out _));
        Assert.Empty(library.SyncWithPayda([], out _));
        Assert.Equal("üçüncü IBAN", library.Replies[0].Content);
    }

    [Fact] public void OwnEditsAreNeverOverwritten()
    {
        var library = new ReadyReplyLibrary();
        library.Import([("Almancı Revolut", "/alm", "eski IBAN")]);
        library.SyncWithPayda(Bank("eski IBAN"), out _);
        library.Replies[0].Content = "eski IBAN + kendi notum";
        Assert.Empty(library.SyncWithPayda(Bank("yeni IBAN"), out _));
        Assert.Equal("eski IBAN + kendi notum", library.Replies[0].Content);
    }

    [Fact] public void OldImportWithoutLinkIsRepairedOnlyWhenUntouched()
    {
        var now = DateTimeOffset.Now;
        var library = new ReadyReplyLibrary();
        library.Replies.Add(new ReadyReply { Label = "Almancı Revolut", Abbreviation = "/alm", Content = "eski IBAN", CreatedAt = now, ModifiedAt = now });
        library.Replies.Add(new ReadyReply { Label = "Fiyat Listesi", Abbreviation = "/fiyat", Content = "kendi listem", CreatedAt = now, ModifiedAt = now.AddMinutes(3) });
        Assert.Single(library.SyncWithPayda(Bank("yeni IBAN"), out _));
        Assert.Equal("yeni IBAN", library.Replies[0].Content);
        Assert.Equal("kendi listem", library.Replies[1].Content);
    }

    [Fact] public void LibraryRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), "gozcu-test-" + Guid.NewGuid() + ".json");
        var library = new ReadyReplyLibrary { ExpansionEnabled = false };
        library.Replies.Add(R("/x1", "içerik"));
        library.Save(path);
        var loaded = ReadyReplyLibrary.Load(path);
        File.Delete(path);
        Assert.False(loaded.ExpansionEnabled);
        Assert.Equal("içerik", loaded.Replies.Single().Content);
        Assert.Empty(loaded.ActiveReplies);
    }
}

public class ChatReadCadenceTests
{
    [Theory]
    [InlineData(false, false, 0, 1500)]
    [InlineData(true, false, 40, 350)]
    [InlineData(true, true, 40, 850)]
    [InlineData(true, false, 500, 1000)]
    [InlineData(true, true, 25000, 2000)]
    public void QuietAndSlowReadsBackOff(bool active, bool unchanged, long elapsed, int expected)
    {
        Assert.Equal(expected, ChatReadCadence.NextDelay(active, unchanged, elapsed, 350, 850));
    }

    [Theory]
    // Olay, ön pencere değişimi, değişen başlık ya da önceki turda sohbet yoksa: hemen.
    [InlineData(true, false, true, true, 60000, 0, true)]
    [InlineData(false, true, true, true, 60000, 0, true)]
    [InlineData(false, false, false, true, 60000, 0, true)]
    // Başlık biliniyor, kullanıcı dokunuyor: 2 sn'de bir güvenlik okuması (arada tek noktaya sorulur).
    [InlineData(false, false, true, true, 500, 1500, false)]
    [InlineData(false, false, true, true, 500, 2000, true)]
    // Başlık biliniyor, 3 sn'dir girdi yok: 30 sn'de bir.
    [InlineData(false, false, true, true, 3500, 20000, false)]
    [InlineData(false, false, true, true, 3500, 30000, true)]
    // Başlık yok (sohbet açık değil): girdi varken her turda, yokken 15 sn'de bir.
    [InlineData(false, false, true, false, 1000, 0, true)]
    [InlineData(false, false, true, false, 5000, 9000, false)]
    [InlineData(false, false, true, false, 5000, 15000, true)]
    public void NoInputNoReads(bool changed, bool probe, bool wasActive, bool headerKnown, long idle, long since, bool expected)
    {
        Assert.Equal(expected, ChatReadCadence.NeedsFullRead(changed, probe, wasActive, headerKnown, idle, since));
    }

    [Theory]
    [InlineData(true, 60000, 0, true)]
    [InlineData(false, 200, 0, true)]
    [InlineData(false, 4000, 9000, false)]
    [InlineData(false, 4000, 10000, true)]
    public void ListWaitsWithoutInput(bool changed, long idle, long since, bool expected)
    {
        Assert.Equal(expected, ChatReadCadence.ListNeedsRead(changed, idle, since));
    }
}

public class TelegramSupportTests
{
    [Fact] public void OldAndNewServerAnswersAreTold()
    {
        Assert.True(TelegramSupport.Accepted("Hangi hesap? zorunlu."));
        Assert.True(TelegramSupport.Refused("Geçerli numara girin."));
        Assert.False(TelegramSupport.Accepted("Geçerli numara girin."));
        Assert.False(TelegramSupport.Refused("Çok hızlı."));
    }

    [Fact] public void OnlyUsernameRecordsAreChecked()
    {
        static System.Text.Json.Nodes.JsonObject Json(string text) => System.Text.Json.Nodes.JsonNode.Parse(text)!.AsObject();
        Assert.True(TelegramSupport.CarriesUsername(Json("""{"phone":"@mia99"}""")));
        Assert.True(TelegramSupport.CarriesUsername(Json("""{"data":{"customerPhone":"@mia99"}}""")));
        Assert.False(TelegramSupport.CarriesUsername(Json("""{"phone":"41791234567","data":{"customerPhone":"41"}}""")));
        Assert.False(TelegramSupport.CarriesUsername(Json("""{"pid":"p","op":"done"}""")));
    }
}

public class PaydaChangesTests
{
    static PaydaProjectConfig Config(string[] accounts, string[] banks) => new("p", "Demo", [.. accounts], [.. banks], ["Video"], ["Samimi"], []);

    [Fact] public void NewAccountAndRemovedBankAreNamed()
    {
        var parts = PaydaChanges.Describe(Config(["Lara"], ["Ziraat", "Akbank"]), Config(["Lara", "Shirin"], ["Ziraat"]));
        Assert.Equal("Payda’dan geldi: yeni hesap Shirin · silinen banka Akbank", PaydaChanges.Message(parts));
    }

    [Fact] public void SameContentIsSilentEvenInNewLists()
    {
        Assert.True(PaydaChanges.Same(Config(["Lara"], ["Ziraat"]), Config(["Lara"], ["Ziraat"])));
        Assert.False(PaydaChanges.Same(Config(["Lara", "Mia"], []), Config(["Mia", "Lara"], [])));
        Assert.Null(PaydaChanges.Message(PaydaChanges.Describe(Config(["Lara", "Mia"], []), Config(["Mia", "Lara"], []))));
    }

    [Fact] public void SnippetEditIsNotReportedAsNew()
    {
        PaydaSnippet[] old = [new("Bankalar", "Ziraat IBAN", "TR00"), new("Fiyat", "Liste", "50.-")];
        PaydaSnippet[] now = [new("Bankalar", "Ziraat IBAN", "TR11"), new("Bankalar", "Papara", "123")];
        Assert.Equal(["yeni hazır not Papara", "silinen hazır not Liste", "güncellenen hazır not Ziraat IBAN"], PaydaChanges.Describe(old, now));
        Assert.Empty(PaydaChanges.Describe(old, old));
    }

    [Theory]
    [InlineData(true, 14, false)]
    [InlineData(true, 18, true)]
    [InlineData(false, 100, false)]
    [InlineData(false, 118, true)]
    public void LooksOftenOnlyWhenInUse(bool inUse, int seconds, bool expected)
    {
        var now = new DateTime(2026, 12, 25, 12, 0, 0);
        Assert.Equal(expected, PaydaChanges.IsDue(now.AddSeconds(-seconds), now, inUse));
    }
}

public class HeaderOcrTests
{
    [Fact] public void SuggestOnlyAnUnambiguousInternationalNumber()
    {
        Assert.Equal("+41798417953", PaydaPhone.SuggestFromHeader(["+41 79 841 79 53", "çevrimiçi"]));
        Assert.Null(PaydaPhone.SuggestFromHeader(["+41 79 841 79 53", "079 666 40 13"]));
        Assert.Null(PaydaPhone.SuggestFromHeader(["Anna +41 79 841 79 53", "14:02"]));
        Assert.Null(PaydaPhone.SuggestFromHeader(["++41798417953"]));
        Assert.Null(PaydaPhone.SuggestFromHeader(["5551112233"]));
        Assert.Null(PaydaPhone.SuggestFromHeader([]));
    }
}
