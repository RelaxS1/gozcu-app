using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Sohbetten doldurulan kayıt formu (Mac'teki PaydaFormView) — Payda'nın tek formunun aynası (Hesap → Tür → Banka → Liste →
/// Üslup). Her zaman ALMADI (görüşme) olarak açılır; Tutar girilince ALDI (satış) olur. Seçeneklerin hepsi Payda'dan gelir
/// (sahip 2026-12-07). Sahibin varsayılanları: para birimi CHF; görüşmede Belirtmedi · Görmedi · Göstermedim · Almadı.
/// </summary>
public sealed class FormContent : UserControl
{
    public const string UnspecifiedWant = "Belirtmedi";
    static readonly (string Code, string Label)[] Outcomes = [("refused", "Almadı"), ("negative", "Olumsuz"), ("nofollow", "Dönmedi")];
    static readonly string[] Currencies = ["CHF", "TL", "EUR", "USD"];

    readonly PaydaService service;
    readonly Action close;
    readonly SaleDraft? draft;
    readonly string? projectId;
    readonly string? accountSource;
    bool? renderedSale;
    string? ocrSuggestion;
    readonly string clientTxnId = Guid.NewGuid().ToString();

    // kind: Payda "Tür"ü — aldıysa ne aldı, almadıysa ne istedi (Payda web'de iki durumda aynı alan).
    string phone = "", account = "", bank = "", currency = "CHF", kind = "", tone = "", priceList = PaydaProjectConfig.NotShown,
        note = "", want = "", bankSeen = "yok", outcome = "refused";
    /// <summary>Karttaki Cam/Buluşma istiyor'dan açıldı ve Payda'da o tür yok: Payda web'deki aynı düğmenin kaydı seçili gelir.</summary>
    string? quickCode;
    readonly TextBox amountBox = new() { FontSize = 26, FontWeight = FontWeights.Bold, BorderThickness = new Thickness(0), Background = Brushes.Transparent, MinWidth = 90 };
    readonly ContentControl left = new();
    readonly TextBlock heading = Ui.Text("", 18, FontWeights.Bold);
    readonly TextBlock subheading = Ui.Caption("");
    readonly TextBlock error = Ui.Text("", 12.5, color: Ui.Orange, wrap: true);
    readonly Button submit;
    readonly StackPanel amountExtras = new();
    readonly Border amountBox2;

    double? Amount => double.TryParse(amountBox.Text.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
    bool IsSale => Amount is not null;

    public FormContent(PaydaService service, Action close, string initialAmount = "", string? ocrSuggestion = null)
    {
        this.service = service;
        this.close = close;
        projectId = service.Settings.ProjectId;
        accountSource = service.AccountSource(service.CurrentChat);
        draft = service.MakeDraft();
        Fill();
        this.ocrSuggestion = phone.Length == 0 ? ocrSuggestion : null;
        amountBox.Text = initialAmount;
        amountBox.TextChanged += (_, _) => Refresh();

        submit = Ui.Button("Görüşmeyi kaydet", async () => await SubmitAsync(), primary: true);
        submit.IsDefault = true;
        var cancel = Ui.Button("Vazgeç", close);
        cancel.IsCancel = true;

        var accountInfo = Ui.Column(0, Ui.Caption("Görüşülen hesap"), Ui.Text("", 13, FontWeights.SemiBold));
        accountInfo.HorizontalAlignment = HorizontalAlignment.Right;
        var top = new DockPanel();
        DockPanel.SetDock(accountInfo, Dock.Right);
        top.Children.Add(accountInfo);
        top.Children.Add(Ui.Column(0, heading, subheading));
        this.accountInfo = accountInfo;

        var currencyBox = Ui.Combo(Currencies, currency, c => { currency = c; Refresh(); }, 92);
        amountBox2 = Ui.Box(Ui.Row(6, amountBox, currencyBox), null, 10, new Thickness(10, 6, 8, 6));
        var right = Ui.Column(8, Ui.Text("Tutar", 12, FontWeights.SemiBold, Ui.Secondary), amountBox2, amountExtras);
        right.Width = 240;
        right.Margin = new Thickness(18, 0, 0, 0);

        var body = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        body.Children.Add(right);
        body.Children.Add(left);
        body.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 680;
            DockPanel.SetDock(right, narrow ? Dock.Top : Dock.Right);
            right.Width = narrow ? double.NaN : 240;
            right.Margin = narrow ? new Thickness(0, 0, 0, 12) : new Thickness(18, 0, 0, 0);
        };

        var footer = new DockPanel { LastChildFill = false };
        var buttons = Ui.Row(8, cancel, submit);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(Ui.Text("Kayıt Payda’nın kurallarından geçer; sen onaylamadan hiçbir şey gönderilmez.", 11, color: Ui.Tertiary));

        Content = service.Config is null
            ? Ui.Column(12, Ui.Text("Payda projesi yüklenmedi. Gözcü → Payda bölümünden giriş yapıp proje seç.", 13, wrap: true), cancel)
            : Ui.Column(14, top, body, error, footer);
        Refresh();
    }

    readonly StackPanel accountInfo;

    void Fill()
    {
        if (draft is null) return;
        phone = draft.Phone?.Value ?? "";
        account = draft.Account?.Value ?? "";
        bank = draft.Bank?.Value ?? "";
        currency = draft.Currency?.Value ?? "CHF";
        tone = draft.Tone?.Value ?? "";
        priceList = draft.PriceList.Value;
        if (draft.Category is { } c && TouchChoices.FirstOrDefault(o => string.Equals(o.Label, c.Value, StringComparison.CurrentCultureIgnoreCase)) is { } option)
            kind = option.Id;
        if (draft.Amount is { } a) want = $"{(draft.Category is null ? "" : draft.Category.Value + " · ")}{a.Value} {draft.Currency?.Value}";
        bankSeen = draft.Bank?.Value ?? "yok";
        ApplyCamRule();
    }

    /// <summary>Almadı: "Ne istedi?" seçenekleri (Payda listesi; gerekirse karttan gelen hızlı talep başta).</summary>
    List<TouchOption> TouchChoices
    {
        get
        {
            var options = service.TouchOptions;
            if (quickCode is { } code && !options.Any(o => o.Code == code))
                options.Insert(0, new TouchOption("hizli:" + code, code == "bulusma" ? "Buluşma istiyor" : "Cam istiyor", code));
            return options;
        }
    }
    TouchOption? ChosenTouch => TouchChoices.FirstOrDefault(o => o.Id == kind);

    /// <summary>"Cam istiyor" ya da "Buluşma" seçili: hiçbir şey gösterilmedi (banka Görmedi, liste Göstermedim, sonuç Almadı).</summary>
    bool CamChosen => !IsSale && PaydaCategories.MeansNothingShown(ChosenTouch?.Code ?? "");

    void ApplyCamRule()
    {
        if (!CamChosen) return;
        bankSeen = "yok";
        priceList = PaydaProjectConfig.NotShown;
        outcome = "refused";
    }

    /// <summary>"Ne istedi?" kutusundan seçenek seçilmiş gibi (sınama).</summary>
    public void SelectWant(string label)
    {
        kind = TouchChoices.FirstOrDefault(o => o.Label == label)?.Id ?? "";
        ApplyCamRule();
        BuildLeft();
    }

    /// <summary>Karttaki Cam/Buluşma istiyor hesap bilinmeden basıldı: form o talep seçili açılır, yalnız hesap seçilir.</summary>
    public void SelectQuick(string code)
    {
        quickCode = code;
        kind = TouchChoices.FirstOrDefault(o => o.Code == code)?.Id ?? "";
        amountBox.Text = "";
        ApplyCamRule();
        BuildLeft();
    }

    /// <summary>Aldı ↔ Almadı geçişinde tür korunur (Payda'da tek alan); satılamayan talep (cam/buluşma) satışta temizlenir.</summary>
    void KeepKindValid()
    {
        if (IsSale && !service.SaleOptions.Contains(kind)) kind = "";
        if (!IsSale && kind.Length > 0 && ChosenTouch is null) kind = "";
    }

    void Refresh()
    {
        heading.Text = IsSale ? "Aldı · satış" : "Almadı · görüşme";
        heading.Foreground = IsSale ? Ui.Green : Ui.Purple;
        subheading.Text = IsSale ? "Tutar girildi; satış olarak kaydedilecek." : "Aldıysa sağa tutarı yaz; satışa döner.";
        submit.Content = IsSale ? "Satışı kaydet" : "Görüşmeyi kaydet";
        ((TextBlock)accountInfo.Children[1]).Text = account.Length == 0 ? "seçilmedi" : account;
        ((TextBlock)accountInfo.Children[1]).Foreground = account.Length == 0 ? Ui.Orange : Ui.Primary;
        amountBox2.Background = IsSale ? new SolidColorBrush(Color.FromArgb(0x22, 0x16, 0xA3, 0x4A)) : Ui.Layer;
        if (renderedSale != IsSale)
        {
            renderedSale = IsSale;
            KeepKindValid();
            BuildLeft();
        }
        BuildAmountExtras();
    }

    void BuildLeft()
    {
        if (service.Config is not { } config) return;
        var grid = new Ui.FormGrid(128);
        var phoneBox = new TextBox { Text = phone, Width = 240, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Numara (+41 79 …) ya da Telegram kullanıcı adı (@aliveli)" };
        System.Windows.Automation.AutomationProperties.SetName(phoneBox, "Müşteri numarası veya Telegram kullanıcı adı");
        phoneBox.TextChanged += (_, _) => phone = phoneBox.Text;
        var numberEntry = Ui.Column(4, phoneBox);
        if (ocrSuggestion is { } candidate)
        {
            var useNumber = Ui.Button($"{candidate} numarasını kullan", () =>
            {
                phoneBox.Text = candidate;
                ocrSuggestion = null;
                BuildLeft();
            }, small: true);
            useNumber.HorizontalAlignment = HorizontalAlignment.Left;
            numberEntry.Children.Add(Ui.Caption("Ekrandan önerildi. Açık sohbetle karşılaştır.", wrap: true));
            numberEntry.Children.Add(useNumber);
            phoneBox.TextChanged += (_, _) => useNumber.IsEnabled = string.IsNullOrWhiteSpace(phoneBox.Text);
        }
        grid.AddRow("Müşteri", numberEntry, draft?.Phone is null ? "Numara ya da Telegram kullanıcı adı (@ad)"
            : TelegramId.PeerOf(draft.Phone.Value) is not null ? "Kullanıcı adı yok: Telegram kimliğiyle kaydedilir. Numarasını biliyorsan onu yaz."
            : service.CurrentChat?.FromMemory == true ? "Bu kişi için daha önce yazdığın; yanlışsa düzelt" : draft.Phone.Source);
        grid.AddRow("Hesap", Pick(config.Accounts, account, v => { account = v; Refresh(); }), accountSource ?? draft?.Account?.Source);
        if (IsSale)
        {
            // ALDI — Payda'nın satış kapıları: tür · banka · fiyat listesi · üslup (sunucu txn.js ile aynı).
            var categories = service.SaleOptions;
            if (categories.Count == 0)
                grid.AddRow("Ne aldı?", Ui.Text("Payda’da satış türü tanımlı değil — Payda → Ayarlar", 12, color: Ui.Orange));
            else
                grid.AddRow("Ne aldı?", Pick(categories, kind, v => kind = v), draft?.Category?.Source);
            grid.AddRow("Para hangi bankaya?", Pick(config.Banks, bank, v => bank = v, allowEmpty: config.Banks.Count <= 1), draft?.Bank?.Source);
            AddPriceList(grid, config);
            if (config.Tones.Count > 0) grid.AddRow("Üslup", Pick(config.Tones, tone, v => tone = v), draft?.Tone?.Source);
            var noteBox = new TextBox { Text = note, Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            noteBox.TextChanged += (_, _) => note = noteBox.Text;
            grid.AddRow("Not", noteBox);
        }
        else
        {
            // ALMADI — Payda'nın görüşme kapıları: ne istedi · banka gördü mü · fiyat listesi · sonuç (logTouch ile aynı).
            var wantBox = new ComboBox { Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
            wantBox.Items.Add(new ComboBoxItem { Content = UnspecifiedWant, Tag = "" });
            foreach (var option in TouchChoices) wantBox.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.Id });
            wantBox.SelectedItem = wantBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == kind) ?? wantBox.Items[0];
            wantBox.SelectionChanged += (_, _) =>
            {
                if (wantBox.SelectedItem is not ComboBoxItem i || (string)i.Tag == kind) return;
                kind = (string)i.Tag;
                ApplyCamRule();
                Dispatcher.BeginInvoke(BuildLeft);   // banka/liste kutuları kilitlensin
            };
            grid.AddRow("Ne istedi?", wantBox, CamChosen ? $"{ChosenTouch?.Label ?? "Cam istiyor"}: hiçbir şey gösterilmedi"
                : (kind.Length > 0 && draft?.Category is not null ? "Sohbetten önerildi, düzeltebilirsin" : null));
            var bankBox = new ComboBox { Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
            bankBox.Items.Add(new ComboBoxItem { Content = "Görmedi", Tag = "yok" });
            foreach (var b in config.Banks) bankBox.Items.Add(new ComboBoxItem { Content = b, Tag = b });
            bankBox.SelectedItem = bankBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == bankSeen) ?? bankBox.Items[0];
            bankBox.SelectionChanged += (_, _) => { if (bankBox.SelectedItem is ComboBoxItem i) bankSeen = (string)i.Tag; };
            bankBox.IsEnabled = !CamChosen;
            grid.AddRow("Banka gördü mü?", bankBox, CamChosen ? null : draft?.Bank?.Source);
            AddPriceList(grid, config);
            var outcomes = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var (code, label) in Outcomes)
            {
                var radio = new RadioButton { Content = label, GroupName = "sonuc-" + clientTxnId, IsChecked = outcome == code, Margin = new Thickness(0, 0, 8, 0) };
                radio.Checked += (_, _) => outcome = code;
                outcomes.Children.Add(radio);
            }
            grid.AddRow("Sonuç", outcomes);
            var detail = new TextBox { Text = want, Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            detail.TextChanged += (_, _) => want = detail.Text;
            grid.AddRow("Ayrıntı", detail);
        }
        left.Content = grid;
    }

    void AddPriceList(Ui.FormGrid grid, PaydaProjectConfig config)
    {
        var lockList = CamChosen;
        var listBox = Pick(new[] { PaydaProjectConfig.NotShown }.Concat(config.PriceListTitles).Distinct().ToList(), priceList, v => priceList = v);
        listBox.IsEnabled = !lockList;
        grid.AddRow("Fiyat listesi", listBox, lockList ? null : draft?.PriceList.Source);
    }

    static ComboBox Pick(IReadOnlyList<string> options, string value, Action<string> changed, bool allowEmpty = false)
    {
        var items = (allowEmpty || value.Length == 0 ? new[] { "—" } : Array.Empty<string>()).Concat(options).ToList();
        return Ui.Combo(items, value.Length == 0 ? "—" : value, v => changed(v == "—" ? "" : v), 240);
    }

    void BuildAmountExtras()
    {
        amountExtras.Children.Clear();
        if (currency != "TL")
        {
            if (service.Rates?.TryGetValue(currency, out var rate) == true)
                Ui.Add(amountExtras, Ui.Caption($"1 {currency} = {RateSource.Format(rate, 2)} TL" + (Amount is { } a ? $" → {RateSource.Format(a * rate, 0)} TL" : "")), 0);
            else Ui.Add(amountExtras, Ui.Text("Canlı kur alınıyor…", 11.5, color: Ui.Orange), 0);
        }
        if (amountBox.Text.Length == 0 && draft?.Amount is { } suggested && draft.Currency is { } suggestedCurrency)
        {
            var button = Ui.Button($"＋ Sohbette yazdığın: {suggested.Value} {suggestedCurrency.Value}", () =>
            {
                currency = suggestedCurrency.Value;
                amountBox.Text = suggested.Value;
            }, small: true);
            button.Foreground = Ui.Green;
            Ui.Add(amountExtras, button, 6);
        }
        if (IsSale) Ui.Add(amountExtras, Ui.Button("↶ Tutarı sil (görüşmeye dön)", () => amountBox.Text = "", small: true), 6);
    }

    /// <summary>Sınama: formu kullanıcı Kaydet'e basmış gibi gönderir.</summary>
    public Task<bool> SubmitForTestAsync() => SubmitAsync();

    async Task<bool> SubmitAsync()
    {
        error.Text = "";
        if (service.Settings.ProjectId != projectId || !service.IsReady)
        {
            error.Text = "Payda projesi değişti. Kaydı doğru projede yeniden aç.";
            return false;
        }
        var number = PaydaPhone.NormalizeTyped(phone);
        if (number.Length == 0 && !string.IsNullOrWhiteSpace(phone))
        {
            error.Text = "Müşteri: geçerli numara ya da Telegram kullanıcı adı yaz (ör. @aliveli — en az 4 karakter; harf, rakam, alt çizgi).";
            return false;
        }
        if (account.Length == 0) { error.Text = "Hesap seç."; return false; }
        bool ok;
        submit.IsEnabled = false;
        try
        {
            if (Amount is { } amount)
            {
                var config = service.Config!;
                if (service.SaleOptions.Count == 0) { error.Text = "Payda’da satış türü tanımlı değil; Payda → Ayarlar’dan ekle."; return false; }
                if (!service.SaleOptions.Contains(kind)) { error.Text = "Ne aldı? Seç."; return false; }
                if (config.Tones.Count > 0 && tone.Length == 0) { error.Text = "Üslup seç."; return false; }
                if (config.Banks.Count > 1 && bank.Length == 0) { error.Text = "Para hangi bankaya girdi? Banka seç."; return false; }
                ok = await service.SubmitSaleAsync(clientTxnId, number, account, bank.Length == 0 ? config.Banks.FirstOrDefault() ?? "" : bank,
                    amount, currency, kind, tone, priceList, note);
            }
            else
            {
                if (number.Length == 0) { error.Text = "Görüşme için müşteri numarası ya da kullanıcı adı gerekli."; return false; }
                var option = ChosenTouch;
                if (CamChosen) ApplyCamRule();   // sohbetten gelen öneri ezilse bile kayıt "hiçbir şey gösterilmedi"
                var text = want.Trim();
                // Payda web gibi: ayrıntı yazılmadıysa "ne istiyor" metni seçilen türün adı; karttan gelen hızlı talepte
                // Payda'nın aynı düğmesinin metni.
                var label = option is null ? null : option.Id.StartsWith("hizli:") ? PaydaCategories.QuickWant(option.Code) : option.Label;
                ok = await service.SubmitTouchAsync(number, account, option?.Code ?? "", text.Length > 0 ? text : label ?? UnspecifiedWant,
                    outcome, bankSeen, priceList);
            }
        }
        finally { submit.IsEnabled = true; }
        if (ok) close(); else error.Text = service.Message;
        return ok;
    }

    protected override async void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        await service.RefreshRatesAsync();
        BuildAmountExtras();
    }
}

/// <summary>Engelle / Dolandırıcı olarak işaretle / Engeli kaldır — Payda blockCustomer (numara bazında, TÜM hesaplarda).</summary>
public static class BlockContent
{
    public static UIElement Build(PaydaService service, BlockMode mode, Action close)
    {
        var phone = service.CurrentChat?.Phone;
        var title = mode switch { BlockMode.Fraud => "Dolandırıcı olarak işaretle", BlockMode.Block => "Engelle", _ => "Engeli kaldır" };
        var explain = mode switch
        {
            BlockMode.Fraud => "Bu müşteri Payda’da DOLANDIRICI olarak işaretlenir ve TÜM hesaplarda engellenir. Ekipten kim bu numarayla yazışırsa kartında kırmızı “DOLANDIRICI” görür.",
            BlockMode.Block => "Bu müşteri TÜM hesaplarda engellenir; başka hesaptan yazarsa da kartta ENGELLİ görünür.",
            _ => "Engel (ve varsa Dolandırıcı işareti) kaldırılır. Payda bunu yalnız yönetici ve ortağa izin verir.",
        };
        var noteBox = new TextBox { Width = 400, HorizontalAlignment = HorizontalAlignment.Left };
        var hint = mode == BlockMode.Fraud ? "Ne yaptı? (ör. sahte dekont, para gelmedi)" : "Neden? (kısa not — tüm ekip görür)";
        var message = Ui.Text("", 12, color: Ui.Orange, wrap: true);
        Button? go = null;
        go = Ui.Button(mode == BlockMode.Fraud ? "Dolandırıcı olarak işaretle" : title, async () =>
        {
            if (phone is null) return;
            go!.IsEnabled = false;
            var ok = await service.SetBlockAsync(phone, mode != BlockMode.Unblock, mode == BlockMode.Fraud, noteBox.Text);
            go.IsEnabled = true;
            if (ok) close(); else message.Text = service.Message;
        }, primary: mode == BlockMode.Unblock, tint: mode == BlockMode.Unblock ? null : Ui.Red);
        go.IsDefault = true;
        go.IsEnabled = phone is not null;
        var cancel = Ui.Button("Vazgeç", close);
        cancel.IsCancel = true;
        var buttons = Ui.Row(8, cancel, go);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var column = Ui.Column(12,
            Ui.Row(10, Ui.Text(mode == BlockMode.Unblock ? "✋" : "⚠", 22, FontWeights.Bold, mode == BlockMode.Unblock ? Ui.Purple : Ui.Red),
                Ui.Column(0, Ui.Text(title, 17, FontWeights.SemiBold), Ui.Caption(phone ?? "Numara okunamadı"))),
            Ui.Text(explain, 13, wrap: true));
        if (mode != BlockMode.Unblock)
        {
            Ui.Add(column, Ui.Caption(hint), 12);
            Ui.Add(column, noteBox, 4);
        }
        Ui.Add(column, message, 8);
        Ui.Add(column, buttons, 8);
        return column;
    }
}

/// <summary>Notlu hatırlatma (Payda setReminder). Bildirim yalnız ekleyene gelir.</summary>
public static class ReminderContent
{
    public static UIElement Build(PaydaService service, Action close)
    {
        var noteBox = new TextBox { Text = "Tekrar yaz", Width = 400, HorizontalAlignment = HorizontalAlignment.Left };
        var due = ReminderPreset.Tomorrow.Due(DateTimeOffset.Now);
        var date = new DatePicker { SelectedDate = due.LocalDateTime.Date, Width = 160 };
        var time = new TextBox { Text = due.LocalDateTime.ToString("HH:mm"), Width = 70 };
        var presets = new WrapPanel();
        foreach (var preset in ReminderPresets.All)
        {
            var p = preset;
            var b = Ui.Button(p.Label(), () =>
            {
                var d = p.Due(DateTimeOffset.Now).LocalDateTime;
                date.SelectedDate = d.Date;
                time.Text = d.ToString("HH:mm");
            }, small: true);
            b.Margin = new Thickness(0, 0, 6, 0);
            presets.Children.Add(b);
        }
        var message = Ui.Text("", 12, color: Ui.Orange, wrap: true);
        var go = Ui.Button("Hatırlat", async () =>
        {
            if (date.SelectedDate is not { } day || !TimeSpan.TryParse(time.Text, CultureInfo.InvariantCulture, out var clock))
            {
                message.Text = "Tarih ve saati kontrol et (ör. 18:30).";
                return;
            }
            var when = new DateTimeOffset(day.Date + clock, TimeZoneInfo.Local.GetUtcOffset(day.Date + clock));
            if (await service.AddReminderAsync(when, noteBox.Text)) close(); else message.Text = service.Message;
        }, primary: true);
        go.IsDefault = true;
        var cancel = Ui.Button("Vazgeç", close);
        cancel.IsCancel = true;
        var buttons = Ui.Row(8, cancel, go);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var chat = service.CurrentChat;
        return Ui.Column(12,
            Ui.Row(10, Ui.Glyph("", 22, Ui.Orange), Ui.Column(0, Ui.Text("Hatırlatma", 17, FontWeights.SemiBold),
                Ui.Caption(string.Join(" · ", new[] { TelegramId.Display(chat?.Phone), service.AccountFor(chat) }.Where(s => s is not null))))),
            noteBox, presets, Ui.Row(8, Ui.Caption("Zaman"), date, time),
            Ui.Caption("Vakti gelince yalnız sana bildirim gelir; ekip görmez."), message, buttons);
    }
}

/// <summary>Sesli mesaj: metni açık hesabın sesiyle seslendirir; dosya Müzik\Gözcü Ses'e yazılır ve panoya dosya olarak kopyalanır.</summary>
public static class VoiceContent
{
    public static UIElement Build(PaydaService service, Action close, string initialText = "") => Parts(service, close, initialText, false, false).View;

    /// <summary>
    /// Ses üretme. <paramref name="embedded"/>: kartın içinde, aşağı doğru açılan dar görünüm (ayrı pencere değil).
    /// "Duygu ekle": Payda'daki etiketler; imlecin olduğu yere Türkçe girer, Payda'ya İngilizcesi gider.
    /// </summary>
    public static (UIElement View, TextBox Text) Parts(PaydaService service, Action close, string initialText, bool embedded, bool tagsOpen)
    {
        var account = service.AccountFor(service.CurrentChat);
        var aliases = service.VoiceAliases ?? [];
        var alias = service.VoiceAlias(account);
        var aliasBox = Ui.Combo(aliases, alias, a => { alias = a; if (account is not null) service.SetVoiceOverride(account, a); }, embedded ? 130 : 180);
        var text = new TextBox
        {
            Text = initialText, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = embedded ? 70 : 110,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxLength = 2000,
        };
        if (!embedded) text.Width = 460;
        var counter = Ui.Caption($"{text.Text.Length}/2000");
        text.TextChanged += (_, _) => counter.Text = $"{text.Text.Length}/2000";
        var status = Ui.Text(service.VoiceStatus, 12, color: Ui.Orange, wrap: true);
        var result = new StackPanel();
        var player = new MediaPlayer();

        // Duygu etiketleri (aranabilir, gruplu)
        var tags = new StackPanel { Visibility = tagsOpen ? Visibility.Visible : Visibility.Collapsed };
        var search = new TextBox { Margin = new Thickness(0, 2, 0, 4) };
        var chips = new StackPanel();
        void Insert(string tag)
        {
            var at = Math.Clamp(text.CaretIndex, 0, text.Text.Length);
            var piece = (at > 0 && !char.IsWhiteSpace(text.Text[at - 1]) ? " " : "") + "[" + tag + "] ";
            text.Text = text.Text.Insert(at, piece);
            text.CaretIndex = at + piece.Length;
            text.Focus();
        }
        void FillChips()
        {
            chips.Children.Clear();
            var groups = PaydaVoiceTags.Groups(search.Text);
            if (groups.Count == 0) chips.Children.Add(Ui.Caption("Bu adla duygu yok."));
            foreach (var group in groups)
            {
                Ui.Add(chips, Ui.Text(group.Title, 11, FontWeights.SemiBold, Ui.Secondary), 6);
                var wrap = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
                foreach (var tag in group.Tags)
                {
                    var t = tag;
                    var chip = Ui.Button("[" + t + "]", () => Insert(t), small: true);
                    chip.Margin = new Thickness(0, 0, 4, 4);
                    chip.Padding = new Thickness(6, 1, 6, 2);
                    chip.Background = Ui.PurpleWash;
                    wrap.Children.Add(chip);
                }
                chips.Children.Add(wrap);
            }
        }
        search.TextChanged += (_, _) => FillChips();
        FillChips();
        tags.Children.Add(Ui.Caption("Duygu ara"));
        tags.Children.Add(search);
        tags.Children.Add(new ScrollViewer { Content = chips, MaxHeight = embedded ? 120 : 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Ui.Add(tags, Ui.Caption("Etiketli metin ElevenLabs’in yeni (v3) sesiyle okunur.", wrap: true), 4);
        Button? tagToggle = null;
        tagToggle = Ui.Button(Ui.IconLabel("\uE76E", "Duygu ekle", 12), () =>
        {
            tags.Visibility = tags.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            tagToggle!.Foreground = tags.Visibility == Visibility.Visible ? Ui.Purple : Ui.Primary;
        }, small: true, tip: "Payda’daki duygu etiketleri: [heyecanlı], [güler], [fısıldar]… İmlecin olduğu yere girer.");
        if (tagsOpen) tagToggle.Foreground = Ui.Purple;

        Button? go = null;
        go = Ui.Button(Ui.IconLabel("\uE720", "Sesi üret"), async () =>
        {
            if (alias is null || text.Text.Trim().Length == 0) { status.Text = alias is null ? "Ses seç." : "Metin yaz."; return; }
            go!.IsEnabled = false;
            status.Text = "Üretiliyor…";
            var path = await service.GenerateVoiceAsync(text.Text.Trim(), alias, account ?? "");
            go.IsEnabled = true;
            status.Text = service.VoiceStatus;
            if (path is null) return;
            CopyFile(path);
            result.Children.Clear();
            var buttons = embedded
                ? Ui.Row(6,
                    Ui.Button(Ui.IconLabel("\uE768", "Dinle", 12), () => { player.Open(new Uri(path)); player.Play(); }, small: true),
                    Ui.Button(Ui.IconLabel("\uE8C8", "Kopyala", 12), () => CopyFile(path), small: true))
                : Ui.Row(6,
                    Ui.Button(Ui.IconLabel("\uE768", "Dinle", 12), () => { player.Open(new Uri(path)); player.Play(); }, small: true),
                    Ui.Button(Ui.IconLabel("\uE71A", "Durdur", 12), () => player.Stop(), small: true),
                    Ui.Button(Ui.IconLabel("\uE8C8", "Tekrar kopyala", 12), () => CopyFile(path), small: true),
                    Ui.Button(Ui.IconLabel("\uE838", "Klasörde göster", 12), () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""), small: true));
            Ui.Add(result, Ui.Box(Ui.Column(6,
                Ui.Text("✔ " + Path.GetFileName(path), 12.5, FontWeights.SemiBold),
                Ui.Caption(embedded ? "Panoda — sohbette Ctrl+V" : "Dosya panoda: sohbette Ctrl+V ile ekle ya da sürükle.", wrap: true),
                buttons), Ui.PurpleWash, 10, new Thickness(10, 8, 10, 8)), 0);
        }, primary: true, small: embedded);
        var cancel = Ui.Button("Kapat", () => { player.Stop(); close(); }, small: embedded);
        if (!embedded) cancel.IsCancel = true;
        var actions = Ui.Row(8, cancel, go);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        if (service.VoiceAliases is null) _ = service.LoadVoicesAsync().ContinueWith(_ => Application.Current.Dispatcher.BeginInvoke(() =>
        {
            aliasBox.Items.Clear();
            foreach (var a in service.VoiceAliases ?? []) aliasBox.Items.Add(a);
            alias = service.VoiceAlias(account);
            if (alias is not null) aliasBox.SelectedItem = alias;
            status.Text = service.VoiceStatus;
        }));
        var toolbar = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(counter, Dock.Right);
        counter.VerticalAlignment = VerticalAlignment.Center;
        toolbar.Children.Add(counter);
        toolbar.Children.Add(tagToggle);
        if (embedded)
        {
            var head = new DockPanel();
            DockPanel.SetDock(aliasBox, Dock.Right);
            head.Children.Add(aliasBox);
            head.Children.Add(Ui.Row(6, Ui.Glyph("\uE720", 13, Ui.Purple), Ui.Text(account ?? "Hesap eşlenmedi", 12.5, FontWeights.SemiBold)));
            var body = Ui.Column(8, head, text, toolbar, tags, status, result, actions);
            return (Ui.Box(body, Ui.PurpleWash, 10, new Thickness(10, 8, 10, 10)), text);
        }
        return (Ui.Column(12,
            Ui.Row(10, Ui.Glyph("\uE720", 22, Ui.Purple), Ui.Column(0, Ui.Text("Sesli mesaj", 17, FontWeights.SemiBold),
                Ui.Caption(account is null ? "Hesap eşlenmedi — sesi kendin seç" : $"Hesap: {account} · ses kendiliğinden seçildi"))),
            Ui.Row(8, Ui.Caption("Ses"), aliasBox), text, toolbar, tags, status, result, actions), text);
    }

    static void CopyFile(string path)
    {
        try { Clipboard.SetFileDropList(new StringCollection { path }); } catch { }
    }
}

/// <summary>Payda'nın ortak metinlerini Hazır Yanıtlar'a aktarma; kısayol ZORUNLU (Gözcü önerir, kullanıcı değiştirir).</summary>
public sealed class ImportContent : UserControl
{
    readonly PaydaService service;
    readonly RepliesStore replies;
    readonly Action? close;
    readonly Dictionary<string, string> shortcuts = new();
    readonly HashSet<string> selected = new();
    readonly Dictionary<string, string> issues = new();
    string result = "";

    public ImportContent(PaydaService service, RepliesStore replies, Action? close, bool compact = false)
    {
        this.service = service;
        this.replies = replies;
        this.close = close;
        Suggest();
        foreach (var s in Importable()) selected.Add(s.Id);
        Render(compact);
    }

    IEnumerable<PaydaSnippet> Importable() => service.Snippets.Where(s => replies.Library.Existing(s.Body) is null);

    void Suggest()
    {
        var taken = replies.Library.Replies.Select(r => r.Abbreviation).ToHashSet();
        foreach (var snippet in service.Snippets.Where(s => !shortcuts.ContainsKey(s.Id) && replies.Library.Existing(s.Body) is null))
        {
            var suggestion = ReadyReplyShortcut.Suggest(snippet.DisplayTitle, taken);
            shortcuts[snippet.Id] = suggestion;
            taken.Add(suggestion);
        }
    }

    void Render(bool compact)
    {
        var column = new StackPanel();
        if (!compact)
            Ui.Add(column, Ui.Column(2, Ui.Text("Payda metinlerini Hazır Yanıtlar’a ekle", 17, FontWeights.SemiBold),
                Ui.Caption("Her metne bir kısayol gerekir; yazınca metin yerine konur.")), 0);
        if (!service.SnippetsAllowed) Ui.Add(column, Ui.Caption("Payda’daki rolün ortak metinleri okumaya izin vermiyor."), 10);
        else if (service.Snippets.Count == 0) Ui.Add(column, Ui.Caption("Payda’da henüz ortak hazır metin yok (Payda → Hazır metinler)."), 10);
        else
        {
            var rows = new StackPanel();
            foreach (var snippet in service.Snippets) Ui.Add(rows, Row(snippet, compact), 4);
            Ui.Add(column, new ScrollViewer { Content = rows, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, 10);
            var add = Ui.Button($"Seçilenleri ekle ({selected.Count})", () => Run(compact), primary: true);
            add.IsEnabled = selected.Count > 0;
            var all = Ui.Button("Hepsini seç", () => { foreach (var s in Importable()) selected.Add(s.Id); Render(compact); });
            var bar = new DockPanel { LastChildFill = false };
            var right = Ui.Row(8);
            if (close is not null) { var c = Ui.Button("Kapat", close); c.IsCancel = true; right.Children.Add(c); }
            Ui.Add(right, add, 8);
            DockPanel.SetDock(right, Dock.Right);
            bar.Children.Add(right);
            bar.Children.Add(all);
            Ui.Add(column, bar, 10);
        }
        if (result.Length > 0) Ui.Add(column, Ui.Caption(result, wrap: true), 6);
        Content = column;
    }

    UIElement Row(PaydaSnippet snippet, bool compact)
    {
        var already = replies.Library.Existing(snippet.Body);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var check = new CheckBox { IsChecked = selected.Contains(snippet.Id), IsEnabled = already is null, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 6, 0) };
        check.Checked += (_, _) => selected.Add(snippet.Id);
        check.Unchecked += (_, _) => selected.Remove(snippet.Id);
        grid.Children.Add(check);
        var texts = Ui.Column(1, Ui.Text(snippet.DisplayTitle, 13, FontWeights.Medium),
            Ui.Text($"{snippet.Category} · {snippet.Body.Replace('\n', ' ')}", 11.5, color: Ui.Secondary));
        if (issues.TryGetValue(snippet.Id, out var issue)) texts.Children.Add(Ui.Text(issue, 11.5, color: Ui.Red));
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        FrameworkElement side;
        if (already is not null) side = Ui.Text("✔ Ekli: " + already.Abbreviation, 12, color: Ui.Green);
        else
        {
            var box = new TextBox { Text = shortcuts.GetValueOrDefault(snippet.Id, ""), Width = compact ? 110 : 130, ToolTip = "Zorunlu. Gözcü önerdi; istediğin gibi değiştir." };
            box.TextChanged += (_, _) => shortcuts[snippet.Id] = box.Text;
            side = box;
        }
        side.Margin = new Thickness(8, 0, 0, 0);
        side.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(side, 2);
        grid.Children.Add(side);
        return grid;
    }

    void Run(bool compact)
    {
        var chosen = service.Snippets.Where(s => selected.Contains(s.Id) && replies.Library.Existing(s.Body) is null).ToList();
        var found = replies.Import(chosen.Select(s => (s.DisplayTitle, shortcuts.GetValueOrDefault(s.Id, ""), s.Body)).ToList());
        issues.Clear();
        for (var i = 0; i < chosen.Count; i++) if (found[i] is { } issue) issues[chosen[i].Id] = issue.Message;
        if (issues.Count == 0) { result = $"{chosen.Count} metin Hazır Yanıtlar’a eklendi."; selected.Clear(); }
        else result = "Hiçbiri eklenmedi: kırmızı kısayolları düzelt.";
        Render(compact);
    }
}
