using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Gozcu.App;

/// <summary>
/// OtoTıklayıcı sayfası — Mac'teki OtoTiklayiciView ile aynı bölümler ve metinler: Etkin + Durum (+ Durdur), Atama
/// (Başlatan tuş, Tekrarlanacak giriş, Varsayılan atamaya dön), Tekrarlama (Çalışma biçimi, Saniyedeki tekrar).
/// Tuş, Mac'teki gibi menüden seçilir: "Klavye tuşu ata…" ya da fare tuşları. (Eski "Başlat" düğmesi kaldırıldı: sol tık
/// tekrarlanırken ilk tık imlecin altındaki düğmenin kendisine düşüp tekrarlamayı hemen durduruyordu.)
/// </summary>
sealed class RepeaterPage : StackPanel
{
    enum Field { Trigger, Output }

    static readonly int[] TriggerButtons = [2, 3, 4];
    static readonly int[] OutputButtons = [0, 1, 2, 3, 4];

    readonly Repeater repeater;
    readonly ContentControl pill = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock state = Ui.Text("", 13, color: Ui.Secondary);
    readonly TextBlock note = Ui.Caption("", wrap: true);
    readonly Button stop;
    readonly Button retry;
    readonly ContentControl triggerHost = new(), outputHost = new();
    readonly CheckBox enabled;
    readonly ComboBox mode;
    readonly Slider rate;
    readonly TextBlock speed = Ui.Text("", 13);
    Window? window;
    Field? recording;
    bool rendering;

    public RepeaterPage(Repeater repeater)
    {
        this.repeater = repeater;
        stop = Ui.Button("Durdur", repeater.StopRepeating, small: true);
        retry = Ui.Button("Yeniden dene", repeater.Refresh, small: true);
        enabled = Ui.Check("Etkin", repeater.Enabled, value => { if (!rendering) repeater.Enabled = value; });
        mode = Ui.Combo(["Basılı tut", "Aç / kapa"], repeater.Mode == RepeaterMode.Hold ? "Basılı tut" : "Aç / kapa",
            value => { if (!rendering) repeater.Mode = value == "Basılı tut" ? RepeaterMode.Hold : RepeaterMode.Toggle; }, 180);
        rate = new Slider { Minimum = 1, Maximum = 100, Value = repeater.Rate, Width = 220, IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        rate.ValueChanged += (_, args) =>
        {
            if (rendering) return;
            repeater.Rate = args.NewValue;
            speed.Text = $"{repeater.Rate:0}";
        };

        var heading = Ui.Row(10, Ui.Title("OtoTıklayıcı"), pill);
        var top = new Ui.FormGrid(170);
        top.AddRow("", enabled);
        top.AddRow("Durum", Ui.Row(10, state, stop, retry));
        var assignment = new Ui.FormGrid(170);
        assignment.AddRow("Başlatan tuş", triggerHost);
        assignment.AddRow("Tekrarlanacak giriş", outputHost);
        var restore = Ui.Button("Varsayılan atamaya dön", () => { FinishCapture(); repeater.RestoreDefaultAssignment(); }, small: true,
            tip: "İleri yan tuşu ile sol tıklama");
        restore.HorizontalAlignment = HorizontalAlignment.Left;
        assignment.AddRow("", restore);
        var repetition = new Ui.FormGrid(170);
        repetition.AddRow("Çalışma biçimi", mode);
        repetition.AddRow("Saniyedeki tekrar", Ui.Row(10, rate, speed));
        Children.Add(Ui.Column(12, heading, Section(null, top), Section("Atama", assignment), Section("Tekrarlama", repetition), note));

        IsVisibleChanged += (_, _) => { if (!IsVisible) FinishCapture(); };
        Loaded += (_, _) =>
        {
            repeater.Changed += Render;
            window = Window.GetWindow(this);
            if (window is not null)
            {
                // Pencere düzeyinde: odak nerede olursa olsun atanan tuş yakalanır. Mac: uygulama arka plana geçince atama biter.
                window.PreviewKeyDown += CaptureKey;
                window.Deactivated += OnDeactivated;
            }
            Render();
        };
        Unloaded += (_, _) =>
        {
            repeater.Changed -= Render;
            if (window is not null)
            {
                window.PreviewKeyDown -= CaptureKey;
                window.Deactivated -= OnDeactivated;
                window = null;
            }
            FinishCapture();
        };
        Render();
    }

    void OnDeactivated(object? sender, EventArgs e) => FinishCapture();

    static Border Section(string? title, UIElement content)
    {
        var column = Ui.Column(8);
        if (title is not null) column.Children.Add(Ui.Text(title, 15, FontWeights.SemiBold));
        column.Children.Add(content);
        return Ui.Box(column, Ui.Layer, 10, new Thickness(16, 12, 16, 14));
    }

    /// <summary>Mac'teki menü: "Klavye tuşu ata…", ayraç, fare tuşları (seçili olan işaretli).</summary>
    void OpenMenu(Field field, Button anchor)
    {
        FinishCapture();
        var current = field == Field.Trigger ? repeater.Trigger : repeater.Output;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        var keyItem = new MenuItem { Header = "Klavye tuşu ata…" };
        keyItem.Click += (_, _) => BeginCapture(field);
        menu.Items.Add(keyItem);
        menu.Items.Add(new Separator());
        foreach (var button in field == Field.Trigger ? TriggerButtons : OutputButtons)
        {
            var choice = RepeaterInput.Mouse(button);
            var item = new MenuItem { Header = RepeaterLabels.Display(choice), IsCheckable = true, IsChecked = current == choice };
            item.Click += (_, _) => Assign(field, choice);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Sayfanın "tuşa bas" durumuna geçer (sınama da bunu kullanır).</summary>
    public void BeginCaptureForTest(bool trigger) => BeginCapture(trigger ? Field.Trigger : Field.Output);

    void BeginCapture(Field field)
    {
        recording = field;
        repeater.SetCapturingKey(true);
        note.Text = "";
        Render();
    }

    void FinishCapture()
    {
        if (recording is null) return;
        recording = null;
        repeater.SetCapturingKey(false);
        Render();
    }

    void CaptureKey(object sender, KeyEventArgs args)
    {
        if (recording is not { } field || args.IsRepeat) return;
        args.Handled = true;
        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (key == Key.Escape) { FinishCapture(); return; }
        Assign(field, RepeaterInput.Key(KeyInterop.VirtualKeyFromKey(key)));
    }

    void Assign(Field field, RepeaterInput input)
    {
        var allowed = field == Field.Trigger ? input.CanTrigger : input.CanOutput;
        if (!allowed)
        {
            note.Text = field == Field.Trigger
                ? "Shift, Ctrl, Alt ve Windows tuşları başlatan tuş olamaz. Başka bir tuşa bas ya da İptal."
                : "Bu giriş tekrarlanamaz. Başka bir tuşa bas ya da İptal.";
            return;
        }
        if (InputConflicts.ForRepeater(input, InputConflicts.Sentence) is { } conflict)
        {
            note.Text = conflict;
            return;
        }
        note.Text = "";
        if (field == Field.Trigger) repeater.Trigger = input;
        else repeater.Output = input;
        FinishCapture();
        Render();
    }

    /// <summary>Son atama denemesinin uyarısı (sınama).</summary>
    public string Note => note.Text;

    UIElement InputRow(Field field)
    {
        if (recording == field)
            return Ui.Row(8, Ui.Text("Bir klavye tuşuna bas", 13, color: Ui.Secondary), Ui.Button("İptal", FinishCapture, small: true));
        var current = field == Field.Trigger ? repeater.Trigger : repeater.Output;
        Button? anchor = null;
        anchor = Ui.Button(Ui.Row(6, Ui.Text(RepeaterLabels.Display(current), 13), Ui.Text("▾", 11, color: Ui.Secondary)),
            () => OpenMenu(field, anchor!), small: true);
        anchor.HorizontalAlignment = HorizontalAlignment.Left;
        System.Windows.Automation.AutomationProperties.SetName(anchor, field == Field.Trigger ? "Başlatan tuş" : "Tekrarlanacak giriş");
        return anchor;
    }

    /// <summary>Mac'teki durum metni ve başlıktaki durum hapı (RepeaterStatusPill).</summary>
    void Render()
    {
        rendering = true;
        try
        {
            enabled.IsChecked = repeater.Enabled;
            mode.SelectedItem = repeater.Mode == RepeaterMode.Hold ? "Basılı tut" : "Aç / kapa";
            if (Math.Abs(rate.Value - repeater.Rate) > 0.01) rate.Value = Math.Clamp(Math.Round(repeater.Rate), 1, 100);
            speed.Text = $"{repeater.Rate:0}";
            triggerHost.Content = InputRow(Field.Trigger);
            outputHost.Content = InputRow(Field.Output);

            var failed = repeater.Enabled && repeater.HookFailed;
            state.Text = repeater.IsRepeating ? "Tekrarlıyor"
                : !repeater.Enabled ? "Kapalı"
                : failed ? "Windows giriş kancası kurulamadı"
                : repeater.Started && !repeater.HookReady ? "Gözcü giriş dinleyicisi bağlanıyor"
                : "Hazır";
            stop.Visibility = repeater.IsRepeating ? Visibility.Visible : Visibility.Collapsed;
            retry.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            var (text, color) = !repeater.Enabled ? ("Kapalı", Ui.Secondary)
                : repeater.IsRepeating ? ("Tıklıyor", Ui.Purple)
                : failed ? ("Kanca yok", Ui.Orange)
                : ($"Hazır · {repeater.Rate:0} tık/sn", Ui.Green);
            pill.Content = Ui.Pill(text, color, Ui.Wash(color, 0x22));
        }
        finally { rendering = false; }
    }
}
