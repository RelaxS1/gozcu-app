using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

public sealed partial class MainWindow
{
    public void RenderReplies()
    {
        var library = replies.Library;
        var page = new StackPanel();
        if (replies.LoadError.Length > 0) page.Children.Add(Ui.Text(replies.LoadError, 12, color: Ui.Red, wrap: true));
        // Mac'teki başlık: durum hapı + "Kısayollar" anahtarı.
        var (pillText, pillColor) = !library.ExpansionEnabled ? ("Kapalı", Ui.Secondary)
            : !InputHooks.Shared.KeyboardReady ? ("Klavye dinleyicisi bağlanıyor", Ui.Orange)
            : ($"Hazır · {library.ActiveReplies.Count} kısayol", Ui.Green);
        var toggle = Ui.Check("Kısayollar", library.ExpansionEnabled, v => { library.ExpansionEnabled = v; replies.Save(); });
        toggle.ToolTip = "Kapalıyken yazdığın kısayollar genişletilmez";
        page.Children.Add(Section("Hazır Yanıtlar", "Kısayolu herhangi bir uygulamada yazdığında, örneğin /merhaba, yerine yanıt metni gelir.",
            Ui.Row(10, Ui.Pill(pillText, pillColor, Ui.Wash(pillColor, 0x22)), toggle),
            Editor(null)));
        var list = new StackPanel();
        foreach (var reply in library.Replies.OrderBy(r => r.Abbreviation, StringComparer.CurrentCulture))
        {
            var row = new DockPanel();
            var buttons = Ui.Row(6,
                Ui.Check("Etkin", reply.Enabled, v => { reply.Enabled = v; replies.Save(); }),
                Ui.Button("Düzenle", () => { repliesHost.Content = Ui.Column(10, Editor(reply), Ui.Button("Listeye dön", RenderReplies, small: true)); }, small: true),
                Ui.Button("Sil", () =>
                {
                    if (MessageBox.Show(this, $"“{reply.DisplayTitle}”\n\nKısayol ve metin kalıcı olarak kaldırılır.", "Bu yanıt silinsin mi?",
                            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    library.Replies.Remove(reply);
                    replies.Save();
                }, small: true));
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(Ui.Column(0, Ui.Text($"{reply.Abbreviation}  ·  {reply.DisplayTitle}", 13, FontWeights.Medium),
                Ui.Text(reply.Content.Length == 0 ? "Metin yok" : reply.Content.Replace('\n', ' '), 11.5, color: Ui.Secondary)));
            Ui.Add(list, row, 8);
        }
        if (library.Replies.Count == 0) list.Children.Add(Ui.Caption("Henüz yanıt yok. Yukarıdan ekle ya da Payda bölümünden metinleri aktar."));
        page.Children.Add(Section($"Yanıtlar ({library.Replies.Count})", null, list));
        var tryBox = new TextBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var tryResult = Ui.Text("Sonuç burada görünür.", 13, color: Ui.Secondary, wrap: true);
        tryBox.TextChanged += (_, _) =>
        {
            var result = ReplyMatcher.Simulate(tryBox.Text, library.ActiveReplies);
            tryResult.Text = tryBox.Text.Length == 0 ? "Sonuç burada görünür." : result;
            tryResult.Foreground = tryBox.Text.Length == 0 || result == tryBox.Text ? Ui.Secondary : Ui.Primary;
        };
        page.Children.Add(Section("Dene", "Kısayolu buraya yaz, örneğin “/merhaba”", tryBox, Ui.Box(tryResult, Ui.Layer, 6, new Thickness(10)),
            Ui.Caption("Kısayol önünde harf yokken çalışır. Yanıt yapıştırılarak eklenir (otomatik düzeltmeye takılmaz); panon hemen geri gelir.", wrap: true)));
        repliesHost.Content = page;
    }

    UIElement Editor(ReadyReply? editing)
    {
        var label = new TextBox { Text = editing?.Label ?? "", Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
        var abbreviation = new TextBox { Text = editing?.Abbreviation ?? "/", Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        var content = new TextBox { Text = editing?.Content ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 90, Width = 460, HorizontalAlignment = HorizontalAlignment.Left };
        var message = Ui.Text("", 12, color: Ui.Red);
        var save = Ui.Button(editing is null ? "Ekle" : "Kaydet", () =>
        {
            var candidate = new ReadyReply { Id = editing?.Id ?? Guid.NewGuid(), Label = label.Text.Trim(), Abbreviation = abbreviation.Text.Trim(), Content = content.Text };
            if (replies.Library.Issue(candidate) is { } issue) { message.Text = issue.Message; return; }
            if (editing is null) replies.Library.Replies.Add(candidate);
            else { editing.Label = candidate.Label; editing.Abbreviation = candidate.Abbreviation; editing.Content = candidate.Content; editing.ModifiedAt = DateTimeOffset.Now; }
            replies.Save();
        }, primary: true, small: true);
        var grid = new Ui.FormGrid(90);
        grid.AddRow("Başlık", label);
        grid.AddRow("Kısayol", abbreviation);
        grid.AddRow("Yanıt metni", content);
        return Ui.Column(6, grid, Ui.Row(10, save, message));
    }
}
