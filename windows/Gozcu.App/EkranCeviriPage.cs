using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using EkranCeviri;
using EkranCeviri.Cekirdek;
using EkranCeviri.Ekran;
using EkranCeviri.Kisayol;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Ana penceredeki "Ekran Çeviri" sayfası (Mac Gözcü'deki TranslationPage). Ekran Çeviri artık Gözcü'nün içinde çalışır:
/// durum hapı, iki büyük eylem ("Bölge seç ve çevir", "Yazdığımı çevir"), ekrandaki çeviriyi kapatma ve canlı çeviri;
/// altında ayrı programın tepsi menüsündeki bütün ayarlar (motor, diller, kim yazıyor, yapay zekâ anahtarı, kısayol,
/// üslup, hafıza, yazı tanıma dilleri, gizlilik). Ayar değişiklikleri Yonetici.AyarDegistir'den geçer (kaydedilir,
/// kısayol yeniden kurulur, ekrandaki çeviri yeni ayarla yenilenir).
/// Sayfa açılınca çeviri motoru kurulur (ilk kullanım); durum kısmı 2 sn'de bir ve her değişimde tazelenir, ayar
/// denetimleri yeniden çizilmez (yazılan metin kaybolmasın).
/// </summary>
public sealed class EkranCeviriPage : ContentControl
{
    static readonly (string Label, string Value)[] Modes =
        [("Alman modu — Almanya + İsviçre (önerilen)", "alman"), ("Yalnız İsviçre Almancası", "isvicre"), ("Otomatik (her dil)", "otomatik")];
    static readonly (string Label, string Value)[] Engines =
        [("Yapay zekâ — en iyi kalite (önerilen)", "ai"), ("Ücretsiz çeviri", "hizli")];
    static readonly (string Label, string Value)[] TypedEngines = [("Yapay zekâ (Grok)", "grok"), ("Ücretsiz (Bing)", "bing")];
    static readonly (string Label, string Value)[] Genders = [("Kadın", "kadin"), ("Erkek", "erkek"), ("Belirtme", "yok")];
    /// <summary>Ekran Çeviri'nin varsayılanı (Ayarlar: KisayolMod 3, KisayolTus 'C').</summary>
    public static readonly Shortcut DefaultHotkey = new(true, true, false, false, 'C');
    static readonly Color TileTop = Color.FromRgb(0x73, 0x6E, 0xE6), TileBottom = Color.FromRgb(0x56, 0x51, 0xC4);

    readonly EkranCeviriServisi service;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    ContentControl statusHost = new();
    ContentControl hotkeyHost = new();
    TextBlock keyStatus = Ui.Caption("");
    Button? removeKey;
    Yonetici? engine;
    string? loadProblem;
    string shownState = "";
    string message = "";
    Brush? messageColor;
    string? hotkeyNote;
    bool recording;
    bool standalone;

    public EkranCeviriPage(EkranCeviriServisi? service = null)
    {
        this.service = service ?? EkranCeviriServisi.Shared;
        timer.Tick += (_, _) => Refresh();
        void OnChanged() => Dispatcher.BeginInvoke(Refresh);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                this.service.Changed += OnChanged;
                timer.Start();
                Refresh();
            }
            else
            {
                this.service.Changed -= OnChanged;
                timer.Stop();
            }
        };
        Render();
    }

    public Yonetici? Engine => engine;

    // ---------- Çizim ----------

    /// <summary>Sayfanın tamamı (motor değişince de: geçiş eski ayarları alıp motoru yeniden kurduysa).</summary>
    public void Render()
    {
        loadProblem = null;
        try { engine = service.Engine; }
        catch (Exception e)
        {
            engine = null;
            loadProblem = e.Message;
            Log.Write($"ekran çeviri kurulamadı: {e.GetType().Name} {e.Message}");
        }
        statusHost = new ContentControl();
        hotkeyHost = new ContentControl();
        keyStatus = Ui.Text("", 12.5, wrap: true);
        removeKey = null;

        var page = new StackPanel();
        page.Children.Add(HeaderSection());
        if (engine is not null)
        {
            page.Children.Add(UsageSection());
            page.Children.Add(TranslationSection());
            page.Children.Add(KeySection());
            page.Children.Add(HotkeySection());
            page.Children.Add(StyleSection());
            page.Children.Add(MemorySection());
            page.Children.Add(OcrSection());
            page.Children.Add(PrivacySection());
        }
        RenderStatus();
        Content = page;
    }

    string State()
    {
        standalone = EkranCeviriServisi.StandaloneRunning;
        var a = service.Settings;
        return string.Join("|", service.Loaded, service.OverlayOpen, service.Busy, a.CanliAcik, a.Motor, a.KisayolAcik, a.KisayolMod, a.KisayolTus,
            a.GrokApiKey.Length > 0, service.HotkeyProblem, service.ActiveHotkey, service.LastNotice?.At, standalone, message, hotkeyNote,
            string.Join(",", Hotkeys.All()));
    }

    void Refresh()
    {
        if (!IsVisible) return;
        // Geçiş motoru yeniden kurduysa (eski ayarlar alındı) bütün denetimler yeni ayarla çizilir.
        if (engine is not null && (!service.Loaded || !ReferenceEquals(service.Engine, engine))) { Render(); return; }
        if (recording) return;
        if (State() != shownState) RenderStatus();
    }

    void Say(string text, Brush? color = null)
    {
        message = text;
        messageColor = color;
        RenderStatus();
    }

    Border HeaderSection()
    {
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (ToolboxCatalog.Shared.Tools.FirstOrDefault(t => t.Id == "translation") is { } tool)
        {
            var icon = ToolboxPresentation.Icon(tool, 40);
            icon.Margin = new Thickness(0, 0, 12, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            header.Children.Add(icon);
        }
        var titles = Ui.Column(2,
            Ui.Text("Ekran Çeviri", 18, FontWeights.SemiBold),
            Ui.Caption("Sohbetteki Almanca mesajları (İsviçre, Bavyera gibi lehçeler dâhil) balonların üstüne Türkçe yazar; " +
                       "kendi Türkçe mesajını karşındakinin lehçesine çevirir. Gözcü’nün içinde çalışır, ayrı program gerekmez.", wrap: true));
        Grid.SetColumn(titles, 1);
        header.Children.Add(titles);
        var column = Ui.Column(12, header, statusHost);
        var box = Ui.Box(column, Ui.Layer, 10, new Thickness(16, 14, 16, 16));
        box.Margin = new Thickness(0, 0, 0, 12);
        return box;
    }

    void RenderStatus()
    {
        shownState = State();
        var a = service.Settings;
        var column = new StackPanel();
        var hotkey = a.KisayolAcik ? KisayolMetni.Metin(a.KisayolMod, a.KisayolTus) : null;

        Border pill;
        if (engine is null) pill = Ui.Pill("Açılamadı", Ui.Red, Ui.Wash(Ui.Red, 0x22));
        else if (service.Busy) pill = Ui.Pill("Çeviriyor…", Ui.Orange, Ui.Wash(Ui.Orange, 0x22));
        else if (service.OverlayOpen) pill = Ui.Pill("Çeviri ekranda", Ui.Purple, Ui.Wash(Ui.Purple, 0x26));
        else if (!service.GermanOcrInstalled) pill = Ui.Pill("Almanca yazı tanıma yok", Ui.Red, Ui.Wash(Ui.Red, 0x22));
        else pill = Ui.Pill("Hazır", Ui.Green, Ui.Wash(Ui.Green, 0x26));
        var motor = a.Motor == "hizli" ? "Ücretsiz çeviri" : a.GrokApiKey.Length > 0 ? "Yapay zekâ (Grok)" : "Yapay zekâ — anahtar yok";
        var detail = engine is null ? "Çeviri motoru kurulamadı: " + loadProblem
            : $"{motor} · Yazdığımı çevir: {hotkey ?? "kısayol kapalı"}";
        column.Children.Add(Ui.Row(10, pill, Ui.Caption(detail)));
        if (engine is null) { statusHost.Content = column; return; }

        var tiles = new Grid();
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var region = Tile("", "Bölge seç ve çevir", "Sohbetin olduğu alanı fareyle çerçevele; çeviriler balonların üstüne oturur.", true,
            () => _ = TranslateRegionAsync());
        region.IsEnabled = !service.Busy;
        var typed = Tile("", "Yazdığımı çevir",
            "Mesaj kutusuna Türkçe yaz, sonra buna" + (hotkey is null ? "" : $" ya da {hotkey} tuşlarına") + " bas.", false,
            () => _ = TranslateTypedAsync());
        Grid.SetColumn(typed, 2);
        tiles.Children.Add(region);
        tiles.Children.Add(typed);
        Ui.Add(column, tiles, 12);

        var close = Ui.Button(Ui.IconLabel("", "Ekrandaki çeviriyi kapat"), () => service.CloseOverlay(), small: true);
        close.IsEnabled = service.OverlayOpen;
        var live = Ui.Check("Canlı çeviri: yeni mesajlar kendiliğinden çevrilir", a.CanliAcik, v => service.SetLive(v));
        live.VerticalAlignment = VerticalAlignment.Center;
        Ui.Add(column, Ui.Row(16, close, live), 12);

        if (message.Length > 0) Ui.Add(column, Ui.Text(message, 12, color: messageColor ?? Ui.Secondary, wrap: true), 10);
        if (standalone)
        {
            var closeOld = Ui.Button("Ayrı programı kapat", () => _ = CloseStandaloneAsync(), small: true, tint: Ui.Orange);
            closeOld.HorizontalAlignment = HorizontalAlignment.Left;
            Ui.Add(column, Ui.Column(6,
                Ui.Text("Ayrı Ekran Çeviri programı hâlâ açık. İkisi birden çalışınca kısayol ve çeviriler karışır.", 12.5, color: Ui.Orange, wrap: true),
                closeOld), 10);
        }
        if (service.LastNotice is { } notice && DateTime.Now - notice.At < TimeSpan.FromMinutes(10))
            Ui.Add(column, Ui.Caption($"Son bildirim — {notice.Title}: {notice.Body}", wrap: true), 10);
        statusHost.Content = column;
        RenderHotkeyStatus();
        UpdateKeyStatus();
    }

    static ControlTemplate? tileTemplate;
    static ControlTemplate TileTemplate => tileTemplate ??= (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="b" CornerRadius="12" BorderThickness="1" BorderBrush="{TemplateBinding BorderBrush}"
                  Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}" SnapsToDevicePixels="True">
            <ContentPresenter HorizontalAlignment="Stretch" VerticalAlignment="Top" TextElement.Foreground="{TemplateBinding Foreground}"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Opacity" Value="0.86"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="b" Property="Opacity" Value="0.7"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="b" Property="Opacity" Value="0.45"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    /// <summary>Mac sayfasındaki büyük eylem kartı: birincil olan araç renginde (#625DD4) dolu, öteki nötr.</summary>
    static Button Tile(string glyph, string title, string detail, bool primary, Action action)
    {
        var fore = primary ? Brushes.White : Ui.Primary;
        Brush dim = primary ? new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)) : Ui.Secondary;
        var content = Ui.Column(6,
            Ui.Glyph(glyph, 22, primary ? Brushes.White : Ui.Purple),
            Ui.Text(title, 14.5, FontWeights.SemiBold, fore),
            Ui.Text(detail, 11.5, color: dim, wrap: true));
        foreach (var child in content.Children) if (child is FrameworkElement e) e.HorizontalAlignment = HorizontalAlignment.Left;
        var button = new Button
        {
            Content = content, Template = TileTemplate, Cursor = Cursors.Hand, MinHeight = 104,
            Padding = new Thickness(16, 14, 16, 14), HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = primary ? new LinearGradientBrush(TileTop, TileBottom, 90) : Ui.Layer,
            BorderBrush = primary ? Brushes.Transparent : Ui.Wash(Ui.Primary, 0x3A),
            Foreground = fore,
        };
        AutomationProperties.SetName(button, title);
        button.Click += (_, _) => action();
        return button;
    }

    static Border Section(string title, string? subtitle, params UIElement[] children)
    {
        var column = Ui.Column(4, Ui.Text(title, 15, FontWeights.SemiBold));
        if (subtitle is not null) column.Children.Add(Ui.Caption(subtitle, wrap: true));
        foreach (var child in children) Ui.Add(column, child, 10);
        var box = Ui.Box(column, Ui.Layer, 10, new Thickness(16, 12, 16, 14));
        box.Margin = new Thickness(0, 0, 0, 12);
        return box;
    }

    static WrapPanel Wrap(params UIElement[] children)
    {
        var panel = new WrapPanel();
        foreach (var child in children)
        {
            if (child is FrameworkElement e) e.Margin = new Thickness(0, 0, 8, 6);
            panel.Children.Add(child);
        }
        return panel;
    }

    static ComboBox Choice((string Label, string Value)[] options, string current, Action<string> changed)
    {
        string? selected = null;
        foreach (var option in options) if (option.Value == current) selected = option.Label;
        var combo = Ui.Combo(options.Select(o => o.Label), selected, width: 320);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0 && combo.SelectedIndex < options.Length) changed(options[combo.SelectedIndex].Value);
        };
        return combo;
    }

    // ---------- Bölümler ----------

    Border UsageSection()
    {
        var a = service.Settings;
        return Section("Nasıl kullanılır", null,
            Ui.Column(6,
                Ui.Text("1. “Bölge seç ve çevir”e bas (ya da saatin yanındaki Gözcü simgesine sağ tıkla → Ekranı çevir) ve sohbetin " +
                        "olduğu alanı fareyle çerçevele. Çeviriler balonların üstüne oturur; sohbet yine senindir, tıklayıp yazabilirsin.", 13, wrap: true),
                Ui.Text("2. Çevirinin üstündeki çubuk: Canlı açıkken yeni mesajlar kendiliğinden çevrilir; Cevap öner, Kopyala ve Kapat da orada.", 13, wrap: true),
                Ui.Text($"3. Kendi mesajın: mesaj kutusuna Türkçe yaz, {KisayolMetni.Metin(a.KisayolMod, a.KisayolTus)} tuşlarına bas → " +
                        "karşındakinin lehçesiyle çevrilip yerine konur.", 13, wrap: true)));
    }

    Border TranslationSection()
    {
        var a = service.Settings;
        var form = new Ui.FormGrid(180);
        form.AddRow("Bana çevir", Choice(Diller.Adlar.Select(d => (Label: d.Ad, Value: d.Kod)).ToArray(),a.HedefDil, v => service.Change(s => s.HedefDil = v)));
        form.AddRow("Karşı tarafın dili", Choice(Modes, a.DilModu, v => service.Change(s => s.DilModu = v)));
        form.AddRow("Çeviri motoru", Choice(Engines, a.Motor, v => service.Change(s => s.Motor = v)));
        form.AddRow("Yazdığımı çevir motoru", Choice(TypedEngines, a.GidenMotor, v => service.Change(s => s.GidenMotor = v)));
        form.AddRow("Ben", Choice(Genders, a.BenCinsiyet, v => service.Change(s => s.BenCinsiyet = v)));
        form.AddRow("Karşımdaki", Choice(Genders, a.KarsiCinsiyet, v => service.Change(s => s.KarsiCinsiyet = v)));
        var checks = Ui.Column(6,
            Ui.Check("Yetişkin içerik sansürlenmesin (+18)", a.Yetiskin, v => service.Change(s => s.Yetiskin = v)),
            Ui.Check("Hız önceliği (daha hızlı ve ucuz, biraz düşük kalite)", a.HizOnceligi, v => service.Change(s => s.HizOnceligi = v)),
            Ui.Check("Önce hızlı göster, sonra kaliteyle düzelt", a.KaliteSonra, v => service.Change(s => s.KaliteSonra = v)),
            Ui.Check("Yazdığımı çevir hızlı modelle (lehçe kalitesi düşebilir)", a.GidenHizOnceligi, v => service.Change(s => s.GidenHizOnceligi = v)),
            Ui.Check("Emoji eklenebilsin", a.EmojiSerbest, v => service.Change(s => s.EmojiSerbest = v)),
            Ui.Check("Giden mesajda noktalama kullanma (WhatsApp üslubu)", a.GidenKarakter, v => service.Change(s => s.GidenKarakter = v)));
        return Section("Çeviri", "Değişiklik hemen kaydedilir; ekrandaki çeviri yeni ayarla yenilenir. Ücretsiz motor seçiliyse " +
                                 "yapay zekâya hiç istek gitmez.", form, checks);
    }

    Border KeySection()
    {
        var box = new PasswordBox
        {
            Width = 340, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "xAI anahtarını buraya yapıştır (xai- ile başlar).",
        };
        var save = Ui.Button("Anahtarı kaydet", () =>
        {
            if (engine is null) return;
            var problem = engine.AnahtarKaydet(box.Password);
            box.Clear();
            if (problem is null) Say("Yapay zekâ anahtarı kaydedildi.", Ui.Green);
            else Say(problem, Ui.Red);
        }, primary: true, small: true);
        removeKey = Ui.Button("Anahtarı sil", () =>
        {
            if (engine is null) return;
            if (MessageBox.Show("Kayıtlı yapay zekâ anahtarı silinsin mi? Sonra yalnız ücretsiz motorla çevrilir.", "Ekran Çeviri",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            engine.AnahtarSil();
            Say("Yapay zekâ anahtarı silindi.");
        }, small: true);
        return Section("Yapay zekâ anahtarı (xAI Grok)",
            "Lehçelerde en iyi çeviri yapay zekâyla olur. Anahtarsız da ücretsiz motorla çalışır ama lehçelerde zayıftır.",
            keyStatus, Ui.Row(8, box, save, removeKey),
            Ui.Caption("Anahtar bu bilgisayarda Windows’un şifrelemesiyle (DPAPI) saklanır; düz metin hiçbir yere yazılmaz ve ekranda " +
                       "tamamı gösterilmez. Anahtarı console.x.ai adresinden alırsın.", wrap: true));
    }

    void UpdateKeyStatus()
    {
        var key = engine?.Ayar.GrokApiKey ?? "";
        keyStatus.Text = key.Length > 0 ? "Kayıtlı anahtar: " + AnahtarKasasi.Maske(key) : "Anahtar yok — yapay zekâ seçiliyse çeviri ücretsiz motora düşer.";
        keyStatus.Foreground = key.Length > 0 ? Ui.Green : Ui.Orange;
        if (removeKey is not null) removeKey.IsEnabled = key.Length > 0;
    }

    Border HotkeySection()
    {
        var a = service.Settings;
        Shortcut? pending = null;
        var recorder = new TextBox
        {
            Text = KisayolMetni.Metin(a.KisayolMod, a.KisayolTus), IsReadOnly = true, Width = 210, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Kutuya tıkla ve kısayol tuşlarına birlikte bas (ör. Ctrl+Alt+C, Ctrl+Shift+T).", IsReadOnlyCaretVisible = false,
        };
        recorder.GotKeyboardFocus += (_, _) =>
        {
            recording = true;
            pending = null;
            hotkeyNote = null;
            service.SuspendHotkey();   // yoksa basılan birleşim kutuya hiç ulaşmaz
            recorder.Text = "Tuşlara bas…";
        };
        recorder.LostKeyboardFocus += (_, _) =>
        {
            recording = false;
            var now = service.Settings;
            recorder.Text = pending?.ToString() ?? KisayolMetni.Metin(now.KisayolMod, now.KisayolTus);
            service.ApplyHotkey();
        };
        recorder.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key == Key.Escape) { pending = null; Keyboard.ClearFocus(); return; }
            var mods = Keyboard.Modifiers;
            var candidate = new Shortcut(mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift),
                mods.HasFlag(ModifierKeys.Windows), KeyInterop.VirtualKeyFromKey(key));
            if (!candidate.IsValid || candidate.Modifiers == 0)
            {
                pending = null;
                recorder.Text = "Ctrl, Alt ya da Win ile birlikte bas";
                return;
            }
            recorder.Text = candidate.ToString();
            if (EkranCeviriServisi.ConflictFor(candidate.Modifiers, (uint)candidate.Key) is { } conflict)
            {
                pending = null;
                hotkeyNote = conflict;
                RenderHotkeyStatus();
                return;
            }
            pending = candidate;
            hotkeyNote = null;
            RenderHotkeyStatus();
        };
        var save = Ui.Button("Kısayolu kaydet", () => SaveHotkey(pending, recorder), primary: true, small: true);
        var reset = Ui.Button($"Varsayılan ({DefaultHotkey})", () => SaveHotkey(DefaultHotkey, recorder), small: true);
        var enabled = Ui.Check("“Yazdığımı çevir” kısayolu açık", a.KisayolAcik, v => service.Change(s => s.KisayolAcik = v));
        return Section("Kısayol",
            "Mesaj kutusuna Türkçe yaz ve kısayola bas: metin karşındakinin diline çevrilip yerine konur. Yalnız mesajlaşma " +
            "uygulamalarında çalışır; panonun eski içeriği geri konur.",
            enabled, Ui.Row(8, Ui.Caption("Kısayol"), recorder, save, reset), hotkeyHost);
    }

    /// <summary>Yeni kısayolu kaydeder. Başka bir Gözcü aracı kullanıyorsa kaydetmez; Windows'ta başka bir uygulama
    /// tutuyorsa eskisine döner. İkisinde de nedenini gösterir (dönüş: sorun ya da null).</summary>
    public string? SaveHotkey(Shortcut? chosen, TextBox? recorder = null)
    {
        string? problem = null;
        if (chosen is not { IsValid: true } || chosen.Modifiers == 0) problem = "Önce kutuya tıkla ve yeni kısayola bas (Ctrl, Alt ya da Win ile).";
        else if (EkranCeviriServisi.ConflictFor(chosen.Modifiers, (uint)chosen.Key) is { } conflict) problem = conflict;
        else
        {
            var before = service.Settings;
            var (oldMod, oldKey) = (before.KisayolMod, before.KisayolTus);
            var mods = chosen.Modifiers;
            var key = (uint)chosen.Key;
            service.Change(s => { s.KisayolMod = mods; s.KisayolTus = key; });
            if (oldMod == mods && oldKey == key) service.ApplyHotkey();   // değişmediyse AyarDegistir kısayolu yeniden kurmaz
            if (service.Settings.KisayolAcik && service.HotkeyProblem is { } refused)
            {
                problem = refused;
                service.Change(s => { s.KisayolMod = oldMod; s.KisayolTus = oldKey; });
            }
        }
        hotkeyNote = problem;
        var now = service.Settings;
        if (recorder is not null) recorder.Text = KisayolMetni.Metin(now.KisayolMod, now.KisayolTus);
        RenderStatus();
        return problem;
    }

    void RenderHotkeyStatus()
    {
        var a = service.Settings;
        TextBlock status;
        if (hotkeyNote is { } note) status = Ui.Text(note, 12.5, color: Ui.Red, wrap: true);
        else if (service.HotkeyProblem is { } problem) status = Ui.Text(problem, 12.5, color: Ui.Red, wrap: true);
        else if (!a.KisayolAcik) status = Ui.Text("Kısayol kapalı. Düğme ve Gözcü simgesinin menüsü yine çalışır.", 12.5, color: Ui.Secondary, wrap: true);
        else if (service.ActiveHotkey is { } active)
            status = Ui.Text($"Çalışıyor: mesaj kutusunda {KisayolMetni.Metin(active.Mods, active.Key)} tuşlarına bas.", 12.5, color: Ui.Green, wrap: true);
        else status = Ui.Text("Kısayol şu an kayıtlı değil.", 12.5, color: Ui.Orange, wrap: true);
        var list = Ui.Column(2);
        foreach (var (owner, mods, key) in Hotkeys.All()) list.Children.Add(Ui.Caption($"• {owner}: {KisayolMetni.Metin(mods, key)}"));
        if (list.Children.Count == 0) list.Children.Add(Ui.Caption("• Şu an kayıtlı genel kısayol yok."));
        var heading = Ui.Text("Gözcü’nün kısayolları", 12.5, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 6, 0, 0);
        hotkeyHost.Content = Ui.Column(4, status, heading, list,
            Ui.Caption("Hazır Yanıtlar ve OtoTıklayıcı tuş birleşimi tutmaz: Ctrl, Alt ya da Win basılıyken devreye girmezler, bu yüzden " +
                       "çakışmazlar. Aynı birleşimi iki araca vermeye çalışırsan ikincisi kaydedilmez ve burada uyarı çıkar.", wrap: true));
    }

    Border StyleSection()
    {
        var box = new TextBox
        {
            Text = service.Settings.Kisilik, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 84, MaxLength = 2000,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var save = Ui.Button("Üslubu kaydet", () =>
        {
            engine?.UslupKaydet(box.Text);
            Say("Üslup kaydedildi.", Ui.Green);
        }, small: true);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        return Section("Nasıl yazayım (üslup)",
            "Türkçe yazdıkların karşı dile çevrilirken mesaj bu karaktere göre yazılır (yalnız yapay zekâ motorunda). " +
            "Örnek: “samimi, kısa cümleler, arada şaka”.", box, save);
    }

    Border MemorySection()
    {
        var a = service.Settings;
        var count = engine?.Hafiza.Adet ?? 0;
        return Section("Hafıza ve günlük",
            "Kayıtlı çeviriler aynı cümleyi bir daha çevirmeden gösterir (daha hızlı, daha ucuz). Sohbet hafızası çeviriyi " +
            "konuşmanın gidişine göre tutarlı kılar. İkisi de yalnız bu bilgisayarda durur.",
            Ui.Check("Sohbet hafızası", a.GecmisAcik, v => service.Change(s => s.GecmisAcik = v)),
            Wrap(
                Ui.Button($"Kayıtlı çevirileri sil… ({count})", () => engine?.HafizayiSil(), small: true),
                Ui.Button("Sohbet geçmişini sil…", () => engine?.GecmisiSil(), small: true),
                Ui.Button("Günlüğü aç", () => OpenFile(Path.Combine(service.Folder, "gunluk.txt"), "Henüz günlük yok."), small: true),
                Ui.Button("Arıza günlüğünü aç", () => OpenFile(ArizaGunlugu.DosyaYolu, "Henüz arıza kaydı yok — bu iyi haber."), small: true),
                Ui.Button("Klasörü aç", () => { try { Process.Start("explorer.exe", service.Folder)?.Dispose(); } catch { } }, small: true)));
    }

    void OpenFile(string path, string missing)
    {
        if (!File.Exists(path)) { Say(missing); return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Say("Açılamadı: " + e.Message, Ui.Red); }
    }

    Border OcrSection()
    {
        var languages = OcrOkuyucu.MevcutDiller();
        var children = new List<UIElement>
        {
            Ui.Text(languages.Count == 0 ? "Bu bilgisayarda hiç yazı tanıma dili bulunamadı." : "Kurulu: " + string.Join(", ", languages), 12.5, wrap: true),
        };
        if (!service.GermanOcrInstalled)
            children.Add(Ui.Text("Almanca yazı tanıma kurulu değil; Almanca mesajlar okunamaz.", 12.5, color: Ui.Red, wrap: true));
        children.Add(Ui.Caption("Almanca eklemek için: Windows Ayarlar → Saat ve dil → Dil ve bölge → Dil ekle → Almanca. " +
                                "Kurarken “Temel yazma” işaretli olsun; yazı tanıma o pakette gelir.", wrap: true));
        return Section("Yazı tanıma dilleri", null, children.ToArray());
    }

    static Border PrivacySection() => Section("Gizlilik", null,
        Ui.Caption("Yazı tanıma bu bilgisayarda yapılır; ekran görüntüsü hiçbir yere gönderilmez. Çeviri için yalnız okunan metin seçtiğin " +
                   "motora gider (yapay zekâ: xAI; ücretsiz: Microsoft Bing ya da Google). Çeviri katmanı ekran paylaşımında ve ekran " +
                   "görüntülerinde görünmez. Ayarlar, anahtar, hafıza ve günlük Gözcü’nün veri klasöründe durur.", wrap: true));

    // ---------- Eylemler ----------

    /// <summary>Gözcü penceresi küçülür, bölge seçilir; seçimden sonra odak Gözcü'den önce öndeki pencereye döner.</summary>
    async Task TranslateRegionAsync()
    {
        var target = EkranCeviriServisi.WindowBehindGozcu();
        if (Window.GetWindow(this) is { } window) window.WindowState = WindowState.Minimized;
        await Task.Delay(350);   // küçülme bitsin, seçim ekranında Gözcü görünmesin
        try { service.TranslateRegion(target); }
        catch (Exception e) { Say("Çeviri başlatılamadı: " + e.Message, Ui.Red); }
    }

    /// <summary>Gözcü penceresi küçülür, önceki pencere (mesaj kutusu) öne gelir ve oradaki metin çevrilir.</summary>
    async Task TranslateTypedAsync()
    {
        var target = EkranCeviriServisi.WindowBehindGozcu();
        if (target == IntPtr.Zero)
        {
            Say("Önce mesaj yazdığın sohbet penceresini aç (WhatsApp, tarayıcı…), Türkçe yaz, sonra buna bas.", Ui.Orange);
            return;
        }
        if (Window.GetWindow(this) is { } window) window.WindowState = WindowState.Minimized;
        Native.SetForegroundWindow(target);
        await Task.Delay(300);
        try { service.TranslateTyped(); }
        catch (Exception e) { Say("Çeviri başlatılamadı: " + e.Message, Ui.Red); }
    }

    async Task CloseStandaloneAsync()
    {
        var (closed, graceful) = await Task.Run(() => EkranCeviriGecis.CloseAllStandalone());
        service.ApplyHotkey();
        Say(closed > 0 ? "Ayrı Ekran Çeviri programı kapatıldı" + (graceful ? "." : " (zorla).") : "Ayrı program zaten kapalı.", Ui.Green);
    }
}
