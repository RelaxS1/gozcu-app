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
        page.Children.Add(Section("Hazır Yanıtlar", "Kısayolu yaz (ör. /ziraat) → Gözcü onu siler ve metni yapıştırır. Her uygulamada çalışır.",
            Ui.Check("Kısayolları genişlet", library.ExpansionEnabled, v => { library.ExpansionEnabled = v; replies.Save(); }),
            Editor(null)));
        var list = new StackPanel();
        foreach (var reply in library.Replies.OrderBy(r => r.Abbreviation, StringComparer.CurrentCulture))
        {
            var row = new DockPanel();
            var buttons = Ui.Row(6,
                Ui.Check("Açık", reply.Enabled, v => { reply.Enabled = v; replies.Save(); }),
                Ui.Button("Düzenle", () => { repliesHost.Content = Ui.Column(10, Editor(reply), Ui.Button("Listeye dön", RenderReplies, small: true)); }, small: true),
                Ui.Button("Sil", () =>
                {
                    if (MessageBox.Show(this, $"“{reply.DisplayTitle}” silinsin mi?", "Gözcü", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    library.Replies.Remove(reply);
                    replies.Save();
                }, small: true));
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(Ui.Column(0, Ui.Text($"{reply.Abbreviation}  ·  {reply.DisplayTitle}", 13, FontWeights.Medium),
                Ui.Text(reply.Content.Replace('\n', ' '), 11.5, color: Ui.Secondary)));
            Ui.Add(list, row, 8);
        }
        if (library.Replies.Count == 0) list.Children.Add(Ui.Caption("Henüz hazır yanıt yok. Yukarıdan ekle ya da Payda bölümünden metinleri aktar."));
        page.Children.Add(Section($"Yanıtlar ({library.Replies.Count})", null, list));
        var tryBox = new TextBox { Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var tryResult = Ui.Caption("");
        tryBox.TextChanged += (_, _) => tryResult.Text = "→ " + ReplyMatcher.Simulate(tryBox.Text, library.ActiveReplies);
        page.Children.Add(Section("Dene", "Buraya yazdığın genişletilmiş hâliyle aşağıda görünür (gerçek uygulamaya bir şey gönderilmez).", tryBox, tryResult));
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
        grid.AddRow("Ad", label);
        grid.AddRow("Kısayol", abbreviation);
        grid.AddRow("Metin", content);
        return Ui.Column(6, grid, Ui.Row(10, save, message));
    }
}
