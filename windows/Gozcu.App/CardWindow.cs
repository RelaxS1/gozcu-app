using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

public enum BlockMode { Block, Fraud, Unblock }

/// <summary>
/// Sohbetin yanında duran küçük müşteri kartı. Odak ÇALMAZ (WS_EX_NOACTIVATE): tıklamak WhatsApp'taki yazıyı bölmez.
/// Menüler açılır pencere yerine kartın içinde açılır (odaksız pencerede açılır menü güvenilmez).
/// </summary>
public sealed class CardWindow : Window
{
    readonly PaydaService service;
    readonly Border shell;
    /// <summary>Dolandırıcı kartında tüm kartı kaplayan kırmızı katman (açılınca birkaç kez yanıp söner, sonra parlak kalır).</summary>
    readonly Border glow;
    readonly ContentControl body = new();
    string? pulsedPhone;
    enum Drawer { None, Snippets, Reminder, Voice }
    /// <summary>Kartın altında açılan ses bölümü: Render her seferinde kartı yeniden kurduğu için bir kez kurulur (yazılan metin kaybolmasın).</summary>
    UIElement? voicePanel;
    TextBox? voiceText;
    IntPtr typingReturnTo;
    bool confirmFraud;
    Drawer open = Drawer.None;
    string? copiedId;

    public Action? OpenForm { get; set; }
    public Action? OpenVoice { get; set; }
    public Action? OpenReminder { get; set; }
    public Action? OpenImport { get; set; }
    public Action<BlockMode>? OpenBlock { get; set; }
    /// <summary>Hesap eşlenmeden "Cam istiyor" / "Buluşma istiyor": form o talep (Payda kodu) seçili açılır.</summary>
    public Action<string>? OpenWantForm { get; set; }
    /// <summary>Kartın yeri (ekran köşesine bağlı). Shell ayardan verir; sürükleyip bırakınca güncellenir.</summary>
    public CardPlacement Placement { get; set; } = CardPlacement.Standard;
    /// <summary>Sürükleyip bırakılınca yeni yer (kaydedilsin diye).</summary>
    public Action<CardPlacement>? PlacementChanged { get; set; }
    /// <summary>Kartın üstündeki ×: kart bu sohbet için gizlenir.</summary>
    public Action? HideRequested { get; set; }
    /// <summary>Yeni sürüm (sürüm, kuruluyor mu); varsa kartın sol üstünde turuncu "Güncelle" düğmesi görünür.</summary>
    public Func<(string Version, bool Busy)?>? UpdateAvailable { get; set; }
    public Action? InstallUpdate { get; set; }
    /// <summary>Eksik izin/ayar sayısı; varsa Güncelle'nin yanında "⚠ İzin" düğmesi (İzinler sayfasını açar).</summary>
    public Func<int>? MissingRequirements { get; set; }
    public Action? OpenPermissions { get; set; }
    public bool PreviewMode { get; set; }
    /// <summary>Kartın gölgesi için pencerenin kenarındaki saydam pay (DIP); yerleşimde görünen kart esas alınır.</summary>
    const double ShadowInset = 8;

    public CardWindow(PaydaService service)
    {
        this.service = service;
        Title = "Gözcü — müşteri kartı";
        Width = 316;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        // Sahip: "görsel arayüzü Mac'teki hâline benzet" → kart Mac'teki gibi HER ZAMAN koyu (HUD paneli), aynı renkler.
        ThemeMode = ThemeMode.Dark;
        using (Ui.DarkScope())
        {
            glow = new Border { CornerRadius = new CornerRadius(13), Background = Ui.Red, Opacity = 0, IsHitTestVisible = false };
            body.Margin = new Thickness(14, 12, 14, 12);
            var layers = new Grid();
            layers.Children.Add(glow);
            layers.Children.Add(body);
            shell = new Border
            {
                Margin = new Thickness(8), CornerRadius = new CornerRadius(14),
                Background = Ui.Surface, BorderBrush = Ui.Stroke, BorderThickness = new Thickness(1), Child = layers,
            };
            shell.SetValue(TextElement.ForegroundProperty, Ui.Primary);
            shell.SetValue(TextElement.FontFamilyProperty, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        }
        // NETLİK: gölge (DropShadowEffect) içeriğe uygulanınca WPF bütün kartı bitmap'e çizip bulanıklaştırır. Gölge ayrı,
        // içeriksiz bir katmanda; yazılar piksel ızgarasına oturur (Display), yerleşim tam piksele yuvarlanır.
        var shadow = new Border { Margin = new Thickness(8), CornerRadius = new CornerRadius(14), Background = Ui.Surface, Effect = Ui.Shadow(), IsHitTestVisible = false };
        var frame = new Grid();
        frame.Children.Add(shadow);
        frame.Children.Add(shell);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);
        Content = frame;
        // Boyu değişince (ses bölümü, başka müşteri) kart bağlı olduğu köşede kalır: "yer değiştirip durmaz".
        // Win32 pencere boyutu SizeChanged'den SONRA uygulanır: yerleşim düzen bitince, içeriğin kendi boyutuyla yapılır.
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(Place));
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        // HIZ: bir sohbet değişiminde servis art arda birkaç kez "değişti" der; kart her birinde baştan kurulmaz, aynı
        // karede TEK kez çizilir.
        service.Changed += ScheduleRender;
        service.ListChanged += ScheduleRender;
        service.ChatChanged += () => Dispatcher.BeginInvoke(() => { CloseVoice(); open = Drawer.None; confirmFraud = false; ScheduleRender(); });
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is FrameworkElement { TemplatedParent: null } source && source is not Button && FindButton(source) is null)
            {
                try { DragMove(); SavePlacement(); } catch (InvalidOperationException) { }
            }
        };
        Render();
    }

    /// <summary>
    /// Kartı kayıtlı köşesine göre yerleştirir (üst köşede aşağı, alt köşede yukarı uzar; ekran dışına taşmaz).
    /// Hesap Win32 piksel koordinatlarında yapılır: farklı ölçekli iki ekranda da kayma olmaz.
    /// </summary>
    public void Place()
    {
        if (PreviewMode || !IsVisible || ActualWidth <= 0 || ActualHeight <= 0) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var rect)) return;
        var screen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Placement.Screen)
            ?? System.Windows.Forms.Screen.PrimaryScreen;
        if (screen is null) return;
        var area = screen.WorkingArea;
        var scale = Native.GetDpiForWindow(hwnd) / 96.0;
        var inset = ShadowInset * scale;
        // Boyut içerikten (WPF), konum Win32'den: Win32 boyutu henüz eskiyse bile kart doğru köşeye oturur.
        double width = ActualWidth * scale - 2 * inset, height = ActualHeight * scale - 2 * inset;
        var (x, y) = Placement.Origin(width, height, area.Width, area.Height);
        int left = (int)Math.Round(area.Left + x - inset), top = (int)Math.Round(area.Top + y - inset);
        if (left == rect.Left && top == rect.Top) return;
        Native.SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>Bırakılan yer: kartın durduğu ekranda en yakın köşeye bağlanır; kenara yakınsa kenara oturur.</summary>
    public void SavePlacement()
    {
        if (PreviewMode) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.GetWindowRect(hwnd, out var rect)) return;
        var screen = System.Windows.Forms.Screen.FromHandle(hwnd);
        var area = screen.WorkingArea;
        var inset = ShadowInset * Native.GetDpiForWindow(hwnd) / 96.0;
        Placement = CardPlacement.Dropped(rect.Left + inset - area.Left, rect.Top + inset - area.Top,
            area.Right - (rect.Right - inset), area.Bottom - (rect.Bottom - inset), screen.DeviceName);
        Log.Write($"kart yeri: {Placement.Corner} {Placement.Dx}x{Placement.Dy}");
        PlacementChanged?.Invoke(Placement);
        Place();
    }

    static Button? FindButton(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is Button b) return b;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (!PreviewMode) Native.MakeNoActivate(new WindowInteropHelper(this).Handle);
    }

    int renderQueued;

    void ScheduleRender()
    {
        if (Interlocked.Exchange(ref renderQueued, 1) == 1) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, new Action(() =>
        {
            Volatile.Write(ref renderQueued, 0);
            Render();
        }));
    }

    public void Render()
    {
        using var darkScope = Ui.DarkScope();
        var root = new StackPanel();
        Ui.Add(root, Handle(), 0);
        Ui.Add(root, Header(), 2);
        if (FraudConfirm() is { } confirm) Ui.Add(root, confirm, 8);
        Ui.Add(root, Body(), 10);
        if (Reminders() is { } reminders) Ui.Add(root, reminders, 10);
        if (Suggestions() is { } suggestions) Ui.Add(root, suggestions, 10);
        Ui.Add(root, Actions(), 12);
        if (OpenPanel() is { } panel) Ui.Add(root, panel, 8);
        if (QuickActions() is { } quick) Ui.Add(root, quick, 8);
        if (service.Message.Length > 0)
        {
            var message = Ui.Caption(service.Message, wrap: true);
            Ui.Add(root, message, 8);
        }
        // Ses: ayrı pencere değil, kartın en altında açılır; kart aşağı doğru uzar (sahip).
        if (open == Drawer.Voice && voicePanel is not null)
        {
            if (voicePanel is FrameworkElement { Parent: Border old }) old.Child = null;
            Ui.Add(root, new Border { Child = voicePanel }, 8);
        }
        body.Content = root;
        UpdateGlow();
    }

    bool IsFraud => service.CurrentChat?.Phone is not null && service.CustomerState == CustomerState.Found && service.Customer is { Fraud: true };

    /// <summary>Sahip: "dolandırıcı kırmızı yansın" — kart kırmızı kenar + kırmızı katman; ilk görünüşte yanıp söner.</summary>
    void UpdateGlow()
    {
        if (!IsFraud)
        {
            pulsedPhone = null;
            glow.BeginAnimation(OpacityProperty, null);
            glow.Opacity = 0;
            shell.BorderBrush = Ui.Stroke;
            shell.BorderThickness = new Thickness(1);
            return;
        }
        shell.BorderBrush = Ui.Red;
        shell.BorderThickness = new Thickness(3);
        var phone = service.CurrentChat?.Phone;
        if (pulsedPhone == phone) return;
        pulsedPhone = phone;
        var pulse = new System.Windows.Media.Animation.DoubleAnimation(0.16, 0.42, TimeSpan.FromMilliseconds(450))
        {
            AutoReverse = true, RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(4),
        };
        pulse.Completed += (_, _) =>
        {
            if (!IsFraud) return;
            glow.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.34, TimeSpan.FromMilliseconds(300)));
        };
        glow.BeginAnimation(OpacityProperty, pulse);
    }

    /// <summary>Sağ üstteki Dolandırıcı'ya basılınca: kart içinde tek onay (çalışan geri alamaz, kaldırmayı yönetici/ortak yapar).</summary>
    UIElement? FraudConfirm()
    {
        if (!confirmFraud || service.CurrentChat?.Phone is not { } phone || IsFraud) return null;
        var yes = Ui.Button(Ui.Text("⚠ Evet, işaretle", 12, FontWeights.SemiBold, Brushes.White), async () =>
        {
            confirmFraud = false;
            await service.SetBlockAsync(PaydaPhone.Normalize(phone), true, true, "");
            Render();
        }, tint: Ui.Red, small: true);
        var no = Ui.Button("Vazgeç", () => { confirmFraud = false; Render(); }, small: true);
        return Ui.Box(Ui.Column(6,
            Ui.Text("Dolandırıcı olarak işaretlensin mi? Numara TÜM hesaplarda engellenir; kaldırmayı yalnız yönetici/ortak yapabilir.", 12, color: Ui.Red, wrap: true),
            Ui.Row(6, yes, no)), Ui.RedWash, 8);
    }

    /// <summary>
    /// Tek dokunuş Cam istiyor. Engelle düğmesi yok — Payda 5 kez almayanda kendisi ENGELLE uyarısı veriyor (sahip).
    /// Engeli kaldır yalnız engelli numarada. (Dolandırıcı: sağ üstte küçük düğme.)
    /// </summary>
    UIElement? QuickActions()
    {
        if (service.CurrentChat?.Phone is null) return null;
        var card = service.CustomerState == CustomerState.Found ? service.Customer : null;
        var row = new WrapPanel();
        Button Quick(string icon, string title, string code, Brush color, Func<Task<bool>> submit)
        {
            var button = Ui.Button($"{icon} {title}", async () =>
            {
                if (service.AccountFor(service.CurrentChat) is null) { OpenWantForm?.Invoke(code); return; }
                await submit();
            }, small: true, tip: $"Tek dokunuşla görüşme: {title} · banka Görmedi · liste Göstermedim · Almadı");
            Ui.Outline(button, color);
            button.IsEnabled = !service.Busy;
            button.Margin = new Thickness(0, 0, 6, 6);
            return button;
        }
        // Sahip: ikisi farklı renk; Buluşma kırmızı değil ama "kötü" görünen bir renk → turuncu.
        row.Children.Add(Quick("🎥", "Cam istiyor", "goruntulu", Ui.Purple, service.QuickCamAsync));
        row.Children.Add(Quick("👥", "Buluşma istiyor", "bulusma", Ui.Orange, service.QuickMeetAsync));
        if (card is { Blocked: true })
        {
            var unblock = Ui.Button("Engeli kaldır", () => OpenBlock?.Invoke(BlockMode.Unblock), small: true, tip: "Payda yalnız yönetici ya da ortağa izin verir");
            unblock.Margin = new Thickness(0, 0, 6, 6);
            row.Children.Add(unblock);
        }
        return row;
    }

    /// <summary>Önizleme: Dolandırıcı onayı açık.</summary>
    public void ShowFraudConfirm() { confirmFraud = true; Render(); }

    /// <summary>Ses bölümünü aç/kapat. Açıkken kart yazı alabilsin diye geçici olarak odak alır; kapanınca sohbete döner.</summary>
    public void ToggleVoice(bool tagsOpen = false, string initialText = "")
    {
        if (open == Drawer.Voice) { CloseVoice(); open = Drawer.None; Render(); return; }
        (UIElement View, TextBox Text) parts;
        using (Ui.DarkScope()) parts = VoiceContent.Parts(service, () => { CloseVoice(); open = Drawer.None; Render(); }, initialText, embedded: true, tagsOpen);
        voicePanel = parts.View;
        voiceText = parts.Text;
        open = Drawer.Voice;
        Render();
        EnableTyping(true);
    }

    void CloseVoice()
    {
        if (voicePanel is null) return;
        voicePanel = null;
        voiceText = null;
        EnableTyping(false);
    }

    void EnableTyping(bool on)
    {
        if (PreviewMode) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (on)
        {
            var foreground = Native.GetForegroundWindow();
            if (Native.ProcessId(foreground) != (uint)Environment.ProcessId) typingReturnTo = foreground;
            Native.SetNoActivate(hwnd, false);
            Activate();
            Dispatcher.BeginInvoke(() => { if (voiceText is not null) { voiceText.Focus(); Keyboard.Focus(voiceText); } }, System.Windows.Threading.DispatcherPriority.Input);
        }
        else
        {
            Native.SetNoActivate(hwnd, true);
            if (typingReturnTo != IntPtr.Zero && Native.IsWindow(typingReturnTo)) Native.SetForegroundWindow(typingReturnTo);
            typingReturnTo = IntPtr.Zero;
        }
    }

    /// <summary>
    /// Sürükleme tutamağı + gizle (×). Sahip: kart hep bir köşede dursun, elle taşınabilsin, yalnız × ile gizlensin.
    /// Kartın boş yerinden de sürüklenir; köşeye yaklaşınca oturur, yeri hatırlanır.
    /// </summary>
    UIElement Handle()
    {
        var grid = new Grid { Margin = new Thickness(0, -6, -6, -4), Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            ToolTip = "Sürükleyerek taşı; ekran köşesine yaklaştırınca oraya oturur. Yeri hatırlanır." };
        grid.Children.Add(new Border
        {
            Width = 38, Height = 4, CornerRadius = new CornerRadius(2), Background = Ui.Tertiary,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        var close = Ui.Button(Ui.Glyph("\uE711", 9, Ui.Secondary), () => HideRequested?.Invoke(),
            tip: "Kartı gizle (başka sohbete geçince yine açılır)", small: true);
        close.Padding = new Thickness(4);
        close.Width = close.Height = 20;
        close.Cursor = Cursors.Arrow;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(close);
        if (UpdateAvailable?.Invoke() is { } update)
        {
            var label = Ui.Text(update.Busy ? "Güncelleniyor…" : "⬆ Güncelle", 11, FontWeights.SemiBold, Brushes.White);
            var button = Ui.Button(label, () => InstallUpdate?.Invoke(), tint: Ui.Orange, small: true,
                tip: $"Gözcü {update.Version} yayımlandı. Tıkla: indirir, doğrular, kurar ve yeniden açar (birkaç saniye).");
            button.Padding = new Thickness(7, 1, 7, 2);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Cursor = Cursors.Arrow;
            button.IsEnabled = !update.Busy;
            grid.Children.Add(button);
        }
        if (MissingRequirements?.Invoke() is > 0 and var missing)
        {
            var label = Ui.Text("⚠ İzin gerekli", 11, FontWeights.SemiBold, Brushes.White);
            var permission = Ui.Button(label, () => OpenPermissions?.Invoke(), tint: Ui.Red, small: true,
                tip: $"Gözcü'nün tam çalışması için {missing} ayar eksik. Tıkla: İzinler sayfası açılır.");
            permission.Padding = new Thickness(7, 1, 7, 2);
            permission.HorizontalAlignment = HorizontalAlignment.Left;
            permission.Cursor = Cursors.Arrow;
            permission.Margin = new Thickness(UpdateAvailable?.Invoke() is null ? 0 : 86, 0, 0, 0);
            grid.Children.Add(permission);
        }
        return grid;
    }

    UIElement Header()
    {
        var chat = service.CurrentChat;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var badge = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = Ui.Purple,
            Child = Ui.Glyph("", 15, Brushes.White), VerticalAlignment = VerticalAlignment.Center,
        };
        ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
        grid.Children.Add(badge);
        var account = service.AccountFor(chat);
        var titles = Ui.Column(0,
            Ui.Text(TelegramId.Display(chat?.Phone) ?? chat?.ChatName ?? (chat?.IsTelegram == true ? "Kullanıcı adı okunamadı" : "Numara okunamadı"), 14, FontWeights.SemiBold, IsFraud ? Ui.Red : null),
            Ui.Caption(string.Join(" · ", new[] { chat?.AppName, account is null ? "Hesap eşlenmedi" : "Hesap: " + account }.Where(s => s is not null))));
        titles.Margin = new Thickness(9, 0, 6, 0);
        Grid.SetColumn(titles, 1);
        grid.Children.Add(titles);
        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        // Sahip: Dolandırıcı vurgulu alan değil, sağ üstte küçük düğme (dokununca kart içinde tek onay).
        if (chat?.Phone is not null && !IsFraud && !confirmFraud)
        {
            var fraud = Ui.Button(Ui.Text("⚠ Dolandırıcı", 11, FontWeights.SemiBold, Ui.Red), () => { confirmFraud = true; Render(); },
                tip: "Dolandırıcı olarak işaretle: numara tüm hesaplarda engellenir, kart kırmızı yanar", small: true);
            fraud.Padding = new Thickness(6, 1, 6, 2);
            Ui.Outline(fraud, Ui.Red);
            fraud.HorizontalAlignment = HorizontalAlignment.Right;
            right.Children.Add(fraud);
        }
        if (service.UnfilledPhones.Count > 0)
        {
            var pill = Ui.Pill("✎ " + service.UnfilledPhones.Count, Ui.Purple, Ui.PurpleWash);
            pill.ToolTip = "Bugün yazıştığın ama Payda’ya girilmemiş sohbet sayısı. Gün sonunda bir kez hatırlatılır.";
            pill.HorizontalAlignment = HorizontalAlignment.Right;
            Ui.Add(right, pill, right.Children.Count > 0 ? 3 : 0);
        }
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return grid;
    }

    UIElement Body()
    {
        var chat = service.CurrentChat;
        if (chat?.Phone is null)
            return Ui.Caption(chat?.IsTelegram == true
                ? (chat.PeerId is not null
                    ? "Telegram numarayı göstermiyor. Kişinin profilini aç, Gözcü kullanıcı adını okur; ya da Kaydet formuna bir kez yaz (@ad)."
                    : "Kullanıcı adı görünmüyor. Telegram’da sağ üstteki Bilgi sütunu açık kalsın, Gözcü oradan kendisi okur. Kişinin kullanıcı adı yoksa Kaydet formuna numarasını bir kez yaz.")
                : chat?.ChatName is not null
                ? "Rehberde kayıtlı kişi; WhatsApp numarasını göstermiyor. Kaydet formunda numarayı bir kez yaz, Gözcü bu kişiyle hatırlar."
                : "Bu sohbette numara okunamadı. Kaydet formunda numarayı elle yazabilirsin.", wrap: true);
        return service.CustomerState switch
        {
            CustomerState.Found when service.Customer is { } card => Found(card),
            CustomerState.NotFound => Ui.Pill("Yeni müşteri — Payda’da kart yok", Ui.Primary, Ui.PurpleWash),
            CustomerState.Failed => Ui.Text(service.CustomerError, 12, color: Ui.Orange, wrap: true),
            _ => new ProgressBar { IsIndeterminate = true, Height = 3, Margin = new Thickness(0, 6, 0, 6) },
        };
    }

    UIElement Found(PaydaCustomer card)
    {
        var column = new StackPanel();
        var risk = card.NoPurchaseRisk(service.RiskThreshold);
        if (card.Fraud)
        {
            var title = Ui.Text("⚠  DOLANDIRICI", 19, FontWeights.Black, Brushes.White);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            // Parıltı ayrı katmanda: efekt yazıya uygulanırsa "DOLANDIRICI" bulanık çizilir.
            var glowLayer = new Border
            {
                Background = Ui.Red, CornerRadius = new CornerRadius(7), IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(0xFF, 0x45, 0x3A), BlurRadius = 14, ShadowDepth = 0, Opacity = 0.8 },
            };
            var banner = new Border { Background = Ui.Red, CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 5, 10, 6), Child = title };
            var bannerStack = new Grid();
            bannerStack.Children.Add(glowLayer);
            bannerStack.Children.Add(banner);
            Ui.Add(column, bannerStack, 0);
            var detail = string.Join(" · ", new[] { card.BlockNote, card.BlockedByName.Length > 0 ? "İşaretleyen: " + card.BlockedByName : "", "tüm hesaplarda geçerli" }
                .Where(s => s.Length > 0).Distinct());
            Ui.Add(column, Ui.Text(detail, 12, FontWeights.SemiBold, Ui.Red, wrap: true), 4);
        }
        else if (card.Blocked)
            Ui.Add(column, Ui.Text("✋ ENGELLİ" + (card.BlockNote.Length > 0 ? " · " + card.BlockNote : ""), 14, FontWeights.Bold, Ui.Red, wrap: true), 0);
        else if (card.RedLine is { } line)
            Ui.Add(column, Ui.Text("⛔ Kırmızı çizgi: " + line, 14, FontWeights.Bold, Ui.Red, wrap: true), 0);
        else if (risk.Warn)
            Ui.Add(column, Ui.Text($"⚠ ENGELLE önerisi · {risk.Accounts.Count} hesapta yazıldı, almadı" + (risk.Reason.Length > 0 ? " · " + risk.Reason : ""),
                12, FontWeights.Bold, Ui.Orange, wrap: true), 0);

        var metrics = Ui.Row(18, Metric(card.Count.ToString(CultureInfo.InvariantCulture), "alım"),
            Metric(RateSource.Format(card.TotalTry, 0) + " ₺", "toplam"));
        if (card.Purchases.Count > 0) metrics.Children.Add(WithMargin(Metric(Ui.Ago(DateTimeOffset.FromUnixTimeMilliseconds((long)card.Purchases.Max(p => p.AtMs))), "son alım"), 18));
        Ui.Add(column, metrics, column.Children.Count == 0 ? 0 : 8);

        var lines = card.History(4);
        if (lines.Count > 0)
        {
            Ui.Add(column, Ui.Text("Geçmiş", 11, FontWeights.SemiBold, Ui.Secondary), 8);
            foreach (var l in lines)
            {
                var icon = Ui.Text(l.Kind == PaydaHistory.Kind.Purchase ? "✔" : "💬", 11, color: l.Kind == PaydaHistory.Kind.Purchase ? Ui.Green : Ui.Secondary);
                icon.Width = 16;
                var texts = Ui.Column(0, Ui.Text($"{l.Account} · {l.BankText}", 12, FontWeights.Medium),
                    Ui.Text($"{Ui.ShortDate(l.AtMs)} · {l.Detail}", 11, color: Ui.Secondary));
                Ui.Add(column, Ui.Row(4, icon, texts), 3);
            }
            var more = card.Purchases.Count + card.Touches.Count - lines.Count;
            if (more > 0) Ui.Add(column, Ui.Text($"+{more} eski kayıt Payda’da", 11, color: Ui.Tertiary), 2);
        }
        if (card.Note.Length > 0) Ui.Add(column, Ui.Caption(card.Note, wrap: true), 6);
        return column;
    }

    static FrameworkElement WithMargin(FrameworkElement element, double left)
    {
        element.Margin = new Thickness(left, 0, 0, 0);
        return element;
    }

    static FrameworkElement Metric(string value, string label) =>
        Ui.Column(0, Ui.Text(value, 14, FontWeights.SemiBold), Ui.Text(label, 11, color: Ui.Secondary));

    UIElement? Reminders()
    {
        var mine = service.CurrentReminders.Take(3).ToList();
        if (mine.Count == 0) return null;
        var column = new StackPanel();
        foreach (var reminder in mine)
        {
            var late = reminder.Due <= DateTimeOffset.Now;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(Ui.Row(6, Ui.Glyph("", 13, late ? Ui.Red : Ui.Orange), Ui.Text($"{reminder.Note} · {Ui.Ago(reminder.Due)}", 12)));
            var done = Ui.Button(Ui.Glyph("", 12, Ui.Green), () => _ = service.CompleteReminderAsync(reminder.Id), tip: "Tamamlandı", small: true);
            Grid.SetColumn(done, 1);
            grid.Children.Add(done);
            Ui.Add(column, grid, 3);
        }
        return column;
    }

    UIElement? Suggestions()
    {
        if (service.CurrentChat is null || service.Suggestions.Count == 0) return null;
        var column = Ui.Column(4, Ui.Text("Sohbete uygun", 11, FontWeights.SemiBold, Ui.Secondary));
        foreach (var snippet in service.Suggestions) Ui.Add(column, SnippetRow(snippet), 4);
        return column;
    }

    UIElement SnippetRow(PaydaSnippet snippet)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(Ui.Column(0, Ui.Text(snippet.DisplayTitle, 12, FontWeights.Medium),
            Ui.Text(snippet.Body.Replace('\n', ' '), 11, color: Ui.Secondary)));
        var copied = copiedId == snippet.Id;
        var button = Ui.Button(Ui.IconLabel(copied ? "" : "", copied ? "Kopyalandı" : "Kopyala", 12), () =>
        {
            if (!service.Copy(snippet)) return;
            copiedId = snippet.Id;
            Render();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) => { timer.Stop(); if (copiedId == snippet.Id) { copiedId = null; Render(); } };
            timer.Start();
        }, small: true);
        button.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(button, 1);
        grid.Children.Add(button);
        return Ui.Box(grid, Ui.PurpleWash, 8, new Thickness(8, 5, 6, 5));
    }

    UIElement Actions()
    {
        var row = new WrapPanel();
        Ui.Add(row, Ui.Button(Ui.IconLabel("", "Kaydet…"), () => OpenForm?.Invoke(), primary: true,
            tip: "Görüşme olarak açılır; tutar girersen satışa döner", small: true), 0);
        if (service.Snippets.Count > 0)
            Ui.Add(row, Toggle("", Drawer.Snippets, "Payda’daki ortak metinler: tıklayınca panoya kopyalanır"), 5);
        if (service.CurrentChat?.Phone is not null)
            Ui.Add(row, Toggle("", Drawer.Reminder, "Hatırlat — bildirim yalnız sana gelir"), 5);
        var voice = Ui.Button(Ui.Glyph("\uE720", 13, open == Drawer.Voice ? Ui.Purple : null), () => ToggleVoice(),
            tip: "Sesli mesaj üret (hesabın sesiyle) — kartın altında açılır", small: true);
        if (open == Drawer.Voice) Ui.Outline(voice, Ui.Purple);
        Ui.Add(row, voice, 5);
        return row;
    }

    Button Toggle(string glyph, Drawer panel, string tip, bool textGlyph = false)
    {
        UIElement content = textGlyph ? Ui.Text(glyph, 13, FontWeights.Bold) : Ui.Glyph(glyph, 13);
        var button = Ui.Button(content, () =>
        {
            open = open == panel ? Drawer.None : panel;
            if (open == Drawer.Snippets) service.RefreshFromPayda();
            Render();
        }, tip: tip, small: true);
        return button;
    }

    UIElement? OpenPanel()
    {
        switch (open)
        {
            case Drawer.Snippets:
            {
                var column = new StackPanel();
                foreach (var group in service.Snippets.GroupBy(s => s.Category).OrderBy(g => g.Key, StringComparer.CurrentCulture))
                {
                    Ui.Add(column, Ui.Text(group.Key, 11, FontWeights.SemiBold, Ui.Secondary), 6);
                    foreach (var snippet in group) Ui.Add(column, SnippetRow(snippet), 3);
                }
                Ui.Add(column, Ui.Button("Hazır Yanıtlar’a ekle (kısayolla)…", () => OpenImport?.Invoke(), small: true), 8);
                return Ui.Box(column, Ui.Layer, 10);
            }
            case Drawer.Reminder:
            {
                var wrap = new WrapPanel();
                foreach (var preset in ReminderPresets.All)
                {
                    var p = preset;
                    var button = Ui.Button(p.Label() + " sonra", async () =>
                    {
                        open = Drawer.None;
                        await service.AddReminderAsync(p.Due(DateTimeOffset.Now), "Tekrar yaz");
                    }, small: true);
                    button.Margin = new Thickness(0, 0, 5, 5);
                    wrap.Children.Add(button);
                }
                var noted = Ui.Button("Notlu hatırlatma…", () => { open = Drawer.None; OpenReminder?.Invoke(); }, small: true);
                noted.Margin = new Thickness(0, 0, 5, 5);
                wrap.Children.Add(noted);
                return Ui.Box(wrap, Ui.Layer, 10);
            }
            default:
                return null;
        }
    }
}
