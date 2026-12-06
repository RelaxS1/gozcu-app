using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

public sealed partial class MainWindow
{
    /// <summary>
    /// Mac'teki ⌃V cümle düzeltmenin Windows karşılığı. Kısayolu kullanıcı seçer (kutuya tıklayıp tuşlara basar).
    /// Kayıt sırasında genel kısayol askıya alınır, yoksa basılan tuş kutuya hiç ulaşmaz.
    /// </summary>
    public void RenderSentence()
    {
        var settings = service.Settings;
        var page = new StackPanel();
        var saved = Shortcut.Parse(settings.SentenceFixShortcut) ?? Shortcut.Default;
        Shortcut? pending = saved;
        var status = Ui.Caption("", wrap: true);
        void ShowStatus(string? problem)
        {
            if (problem is not null) { status.Text = problem; status.Foreground = Ui.Red; return; }
            status.Text = shell.ActiveSentenceShortcut is { } active ? $"Çalışıyor: metni seç, {active} tuşlarına bas." : "Kapalı.";
            status.Foreground = shell.ActiveSentenceShortcut is null ? Ui.Secondary : Ui.Green;
        }
        var recorder = new TextBox
        {
            Text = saved.ToString(), IsReadOnly = true, Width = 210, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Kutuya tıkla ve kısayol tuşlarına birlikte bas (ör. Ctrl+Alt+N, Ctrl+Shift+D, F8).",
            IsReadOnlyCaretVisible = false,
        };
        recorder.GotKeyboardFocus += (_, _) => { shell.ApplySentence(false, null); recorder.Text = "Tuşlara bas…"; };
        recorder.LostKeyboardFocus += (_, _) =>
        {
            recorder.Text = (pending ?? saved).ToString();
            ShowStatus(shell.ApplySentence(settings.SentenceFixEnabled, saved));
        };
        recorder.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            if (key == Key.Escape) { pending = saved; Keyboard.ClearFocus(); return; }
            var mods = Keyboard.Modifiers;
            var candidate = new Shortcut(mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift),
                mods.HasFlag(ModifierKeys.Windows), KeyInterop.VirtualKeyFromKey(key));
            if (candidate.IsValid) { pending = candidate; recorder.Text = candidate.ToString(); ShowStatus(null); }
            else if (candidate.Reserved is { } reserved) { recorder.Text = "Tuşlara bas…"; ShowStatus(reserved); }
            else recorder.Text = "Ctrl, Alt ya da Win ile birlikte bas (F tuşları tek başına olur)";
        };
        var save = Ui.Button("Kısayolu kaydet", () =>
        {
            if (pending is not { IsValid: true } chosen) return;
            var problem = shell.ApplySentence(settings.SentenceFixEnabled, chosen);
            if (problem is null) { settings.SentenceFixShortcut = chosen.ToString(); settings.Save(); saved = chosen; }
            else shell.ApplySentence(settings.SentenceFixEnabled, saved);
            recorder.Text = (problem is null ? chosen : saved).ToString();
            ShowStatus(problem);
        }, primary: true, small: true);
        var reset = Ui.Button($"Varsayılan ({Shortcut.Default})", () =>
        {
            pending = Shortcut.Default;
            var problem = shell.ApplySentence(settings.SentenceFixEnabled, Shortcut.Default);
            if (problem is null) { settings.SentenceFixShortcut = Shortcut.Default.ToString(); settings.Save(); saved = Shortcut.Default; }
            recorder.Text = saved.ToString();
            ShowStatus(problem);
        }, small: true);
        var enabled = Ui.Check("Noktalama düzeltici açık", settings.SentenceFixEnabled, v =>
        {
            settings.SentenceFixEnabled = v;
            settings.Save();
            ShowStatus(shell.ApplySentence(v, saved));
        });
        // Açılışta OtoTıklayıcı'yla çakıştığı için kurulmadıysa nedenini göster ("Kapalı." yerine).
        ShowStatus(settings.SentenceFixEnabled && shell.ActiveSentenceShortcut is null ? InputConflicts.ForSentence(saved, Repeater.Shared) : null);
        page.Children.Add(Section("Noktalama düzeltici", "Bir sohbette (WhatsApp, Ferdium, tarayıcı…) metni seç ve kısayola bas: seçili metin yerinde düzeltilir.",
            enabled,
            Ui.Row(8, Ui.Caption("Kısayol"), recorder, save, reset),
            status,
            Ui.Caption("Kurallar (Almanca): her cümlenin ilk kelimesi büyük harf · cümle içindeki kelimeler küçük harf · " +
                       "Sie / Ihnen / Ihr… olduğu gibi kalır · noktalama işaretleri silinir · boşluk ve satır sonları korunur. " +
                       "Panonun eski içeriği işlemden sonra geri konur.", wrap: true)));
        var input = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 80, Text = "ich glaube, dass Ich recht habe. kommst du auch?" };
        var output = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 80, Background = Ui.Layer };
        void Preview() => output.Text = GermanSentenceFormatter.Format(input.Text);
        input.TextChanged += (_, _) => Preview();
        Preview();
        page.Children.Add(Section("Dene", "Yazdıkça düzeltilmiş hâli altta görünür.", input, output));
        sentenceHost.Content = page;
    }
}
