using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>
    /// EFE (3.4.4): Windows'taki Telegram uygulamasında hiçbir şey okunamıyordu (web sayfası yok). Pencerenin ölçülen yapısı:
    /// başlıkta "Ad – (9999)", üst şeritte Ara · Mesajları ara · Bilgi · Sohbet menü düğmeleri, Bilgi'ye basınca sağda sütun.
    /// </summary>
    static async Task TelegramDesktopTest(Report r, string dir)
    {
        var canvas = new Canvas { Background = Brushes.White };
        var window = new Window { Title = "Telegram", Width = 1000, Height = 560, Left = 0, Top = 0, Content = canvas, Background = Brushes.White, ShowActivated = false };
        var presses = 0;
        var open = false;
        (string Name, string? Username, string? Phone) panel = ("Mia", "@Mia_Kunde", null);
        var person = true;
        string[] listed = ["Mia, çevrimiçi, 2 okunmamış mesaj, Merhaba", "@listedeki_ad", "Leo, Premium, tamam", "Grup, Satış Ekibi, 14:02"];

        void Put(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            canvas.Children.Add(element);
        }
        void Render()
        {
            canvas.Children.Clear();
            var list = new ListBox { Width = 300, Height = 420 };
            foreach (var row in listed) list.Items.Add(new ListBoxItem { Content = row, Height = 62 });
            Put(list, 0, 60);
            var right = open ? 640.0 : 940;
            Button Bar(string label, double x)
            {
                var button = new Button { Content = "·", Width = 36, Height = 50 };
                AutomationProperties.SetName(button, label);
                Put(button, x, 0);
                return button;
            }
            if (person) Bar("Ara", right - 120);
            Bar("Mesajları ara", right - 80);
            var info = Bar("Bilgi", right - 40);
            Bar("Sohbet menü", right);
            info.Click += (_, _) => { presses++; open = !open; Render(); };
            Put(new TextBlock { Text = "@mesajdaki_ad", FontSize = 14 }, 520, 200);
            Put(new TextBlock { Text = "yazdı mı?", FontSize = 14 }, 520, 222);
            if (!open) return;
            Put(new TextBlock { Text = panel.Name, FontSize = 16 }, 780, 110);
            Put(new TextBlock { Text = "son görülme yakınlarda", FontSize = 13 }, 760, 134);
            if (panel.Phone is { } phone)
            {
                Put(new TextBlock { Text = phone, FontSize = 14 }, 700, 200);
                Put(new TextBlock { Text = "Mobil", FontSize = 13 }, 700, 221);
            }
            Put(new TextBlock { Text = "@biyografideki_ad", FontSize = 14 }, 700, 250);
            Put(new TextBlock { Text = "Biyografi", FontSize = 13 }, 700, 271);
            if (panel.Username is not { } username) return;
            Put(new TextBlock { Text = username, FontSize = 14 }, 700, 300);
            Put(new TextBlock { Text = "Kullanıcı adı", FontSize = 13 }, 700, 321);
        }

        var oldMay = ChatReader.MayOpenTelegramInfo;
        var oldOpened = ChatReader.TelegramInfoOpened;
        var opened = false;
        var allowed = false;
        ChatReader.MayOpenTelegramInfo = () => allowed && !opened;
        ChatReader.TelegramInfoOpened = () => opened = true;
        ChatReader.ResetTelegramDesktop();
        try
        {
            Render();
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            async Task<ChatIdentity?> Read(string title)
            {
                window.Title = title;
                await Task.Delay(250);
                return await Task.Run(() => ChatReader.ReadTelegramDesktopForTest(hwnd));
            }
            string Detail(ChatIdentity? c) => $"{c?.Phone ?? "ad yok"} · {c?.ChatName ?? "-"} · {ChatReader.LastTrace}";

            r.Check(await Read("Telegram") is null, "Telegram uygulaması: sohbet seçili değilken kimse okunmadı", ChatReader.LastTrace);
            var closed = await Read("\u2068Mia\u2069 – (9999)");
            r.Check(closed is { Phone: null, ChatName: "Mia", IsTelegram: true } && presses == 0, "Telegram uygulaması: ayar kapalıyken düğmeye basılmadı, kişinin adı başlıktan okundu", Detail(closed));

            allowed = true;
            var mia = await Read("\u2068Mia\u2069 – (9999)");
            SavePng(canvas, System.IO.Path.Combine(dir, "telegram-uygulamasi.png"));
            r.Check(mia is { Phone: "@Mia_Kunde", ChatName: "Mia", PeerId: "@mia_kunde" } && presses == 1 && open && opened,
                "Telegram uygulaması: Bilgi sütunu bir kez açıldı ve kullanıcı adı kendiliğinden okundu", Detail(mia));

            panel = ("Leo", "@leo_99", "+41 79 000 00 09");
            Render();
            var leo = await Read("(2) \u2068Leo\u2069 – (9998)");
            r.Check(leo is { Phone: "@leo_99", ChatName: "Leo" } && presses == 1, "Telegram uygulaması: başka sohbete geçince hiçbir şeye basmadan yeni kişi okundu", Detail(leo));

            var lag = await Read("Ada");
            r.Check(lag is { Phone: null, ChatName: "Ada" } && presses == 1, "Telegram uygulaması: sütun hâlâ önceki kişideyken onun adı yeni kişiye yazılmadı", Detail(lag));

            panel = ("Ada", null, "+41 79 000 00 09");
            Render();
            var ada = await Read("Ada");
            r.Check(ada is { Phone: "+41790000009", ChatName: "Ada" }, "Telegram uygulaması: kullanıcı adı yoksa profilde görünen numara okundu", Detail(ada));

            panel = ("Satış Grubu", null, null);
            person = false;
            Render();
            var group = await Read("Satış Grubu");
            r.Check(group is { Phone: null, ChatName: null } && presses == 1, "Telegram uygulaması: grup müşteri sayılmadı", Detail(group));

            List<ChatListRow> Listed() => ChatReader.TelegramDesktopRowsForTest(hwnd);
            var service = PreviewService(false);
            service.Settings.NameToPhone[(await Task.Run(Listed)).FirstOrDefault()?.NameKey ?? ""] = "@Mia_Kunde";
            var people = (await Task.Run(Listed)).Select(service.ListPerson).ToList();
            r.Check(people.Count == 4 && people[0].Key == "@Mia_Kunde" && people.Skip(1).All(p => p is { Key: null, Unsaved: false }),
                "Telegram uygulaması listesi: tanınan kişi adından bulundu, tanınmayanlara etiket yok", $"{string.Join(",", people.Select(p => PaydaPhone.Mask(p.Key)))} · {ChatReader.LastListTrace}");
            listed = ["Mia, Merhaba", "Mia, Selam", "Leo"];
            Render();
            await Task.Delay(250);
            people = (await Task.Run(Listed)).Select(service.ListPerson).ToList();
            r.Check(people.Count == 1 && people[0].Key is null, "Telegram uygulaması listesi: aynı adlı iki kişide ad kimseye bağlanmadı", ChatReader.LastListTrace);

            person = true;
            open = false;
            ChatReader.ResetTelegramDesktop();
            Render();
            var shut = await Read("Mia");
            r.Check(shut is { Phone: null, ChatName: "Mia" } && presses == 1 && !open, "Telegram uygulaması: kullanıcı sütunu kapattıysa yeniden açılmadı", Detail(shut));
        }
        catch (Exception e) { r.Check(false, "Telegram uygulaması sınaması", e.ToString()); }
        finally
        {
            window.Close();
            ChatReader.MayOpenTelegramInfo = oldMay;
            ChatReader.TelegramInfoOpened = oldOpened;
            ChatReader.ResetTelegramDesktop();
        }
    }
}
