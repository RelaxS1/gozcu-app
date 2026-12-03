using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Gozcu.App;

sealed class RepeaterPage : StackPanel
{
    readonly Repeater repeater;
    readonly TextBlock state = Ui.Caption("", wrap: true);
    readonly Button trigger;
    readonly Button output;
    readonly Button toggle;
    Button? capture;

    public RepeaterPage(Repeater repeater)
    {
        this.repeater = repeater;
        trigger = Ui.Button("", () => Capture(trigger!));
        output = Ui.Button("", () => Capture(output!));
        toggle = Ui.Button("", repeater.ToggleManually);
        var rate = new Slider { Minimum = 1, Maximum = 100, Value = repeater.Rate, Width = 220, IsSnapToTickEnabled = true };
        var speed = Ui.Caption("");
        rate.ValueChanged += (_, args) => { repeater.Rate = args.NewValue; speed.Text = $"{repeater.Rate:0} tekrar/sn"; };
        speed.Text = $"{repeater.Rate:0} tekrar/sn";
        Children.Add(Ui.Column(12, Ui.Title("OtoTıklayıcı"),
            Ui.Check("OtoTıklayıcı açık", repeater.Enabled, enabled => repeater.Enabled = enabled),
            Ui.Row(12, Ui.Caption("Tetik"), trigger),
            Ui.Row(12, Ui.Caption("Tekrarlanacak giriş"), output),
            Ui.Combo(["Aç / kapat", "Basılı tut"], repeater.Mode == RepeaterMode.Hold ? "Basılı tut" : "Aç / kapat",
                mode => repeater.Mode = mode == "Basılı tut" ? RepeaterMode.Hold : RepeaterMode.Toggle),
            Ui.Row(12, rate, speed), Ui.Row(8, toggle, Ui.Button("Varsayılan tuşlar", repeater.RestoreDefaultAssignment)), state));
        IsVisibleChanged += (_, _) => { if (!IsVisible) EndCapture(); };
        Loaded += (_, _) => { repeater.Changed += Render; Render(); };
        Unloaded += (_, _) => { repeater.Changed -= Render; EndCapture(); };
        PreviewKeyDown += CaptureKey;
        PreviewMouseDown += CaptureMouse;
        LostKeyboardFocus += (_, _) => EndCapture();
        Render();
    }

    void Capture(Button button)
    {
        button.Focus();
        capture = button;
        repeater.SetCapturingKey(true);
        Render();
    }

    void EndCapture()
    {
        if (capture is null) return;
        capture = null;
        repeater.SetCapturingKey(false);
        Render();
    }

    void CaptureKey(object sender, KeyEventArgs args)
    {
        if (capture is null) return;
        args.Handled = true;
        if (args.Key == Key.Escape) EndCapture();
        else Assign(RepeaterInput.Key(KeyInterop.VirtualKeyFromKey(args.Key == Key.System ? args.SystemKey : args.Key)));
    }

    void CaptureMouse(object sender, MouseButtonEventArgs args)
    {
        if (capture is null) return;
        args.Handled = true;
        var code = args.ChangedButton switch
        {
            MouseButton.Right => 1,
            MouseButton.Middle => 2,
            _ => (int)args.ChangedButton,
        };
        Assign(RepeaterInput.Mouse(code));
    }

    void Assign(RepeaterInput input)
    {
        if (capture == trigger && input.CanTrigger) repeater.Trigger = input;
        else if (capture == output && input.CanOutput) repeater.Output = input;
        else
        {
            state.Text = "Bu giriş burada kullanılamıyor. Başka bir tuşa bas veya Esc ile çık.";
            return;
        }
        EndCapture();
    }

    void Render()
    {
        const string prompt = "Bir tuşa bas · Esc iptal";
        trigger.Content = capture == trigger ? prompt : RepeaterLabels.Display(repeater.Trigger);
        output.Content = capture == output ? prompt : RepeaterLabels.Display(repeater.Output);
        toggle.Content = repeater.IsRepeating ? "Durdur" : "Başlat";
        toggle.IsEnabled = repeater.Enabled && capture is null;
        state.Text = repeater.IsRepeating ? "Tekrarlanıyor" : repeater.HookFailed ? "Windows giriş kancası kurulamadı." :
            repeater.LastRun is { } last ? $"Son çalışma: {last.Count} tekrar" : "Bekliyor";
    }
}
