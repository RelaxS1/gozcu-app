using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

public sealed partial class MainWindow
{
    public void RenderPayda()
    {
        var page = new StackPanel();
        if (!service.IsSignedIn)
        {
            var email = new TextBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
            var password = new PasswordBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
            var message = Ui.Text(service.Message, 12, color: Ui.Orange, wrap: true);
            var go = Ui.Button("Giriş yap", async () =>
            {
                if (await service.SignInAsync(email.Text, password.Password)) RenderPayda(); else message.Text = service.Message;
            }, primary: true);
            go.IsDefault = true;
            go.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(Section("Payda’ya giriş", "Payda’daki e-posta ve şifrenle gir. Şifre saklanmaz; oturum bu bilgisayarda Windows şifrelemesiyle durur.",
                Ui.Column(4, Ui.Caption("E-posta"), email), Ui.Column(4, Ui.Caption("Şifre"), password), go, message));
            paydaHost.Content = page;
            return;
        }

        var account = Ui.Row(10, Ui.Text("Giriş: " + (service.Client.SignedInEmail ?? ""), 13),
            Ui.Button("Çıkış yap", () => { service.SignOut(); RenderPayda(); }, small: true));
        var projectBox = new ComboBox { Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var project in service.Projects)
        {
            var item = new ComboBoxItem { Content = project.Name, Tag = project.Id };
            projectBox.Items.Add(item);
            if (project.Id == service.Settings.ProjectId) projectBox.SelectedItem = item;
        }
        projectBox.SelectionChanged += async (_, _) =>
        {
            if (projectBox.SelectedItem is ComboBoxItem { Tag: string id } && id != service.Settings.ProjectId)
            {
                await service.SelectProjectAsync(id);
                RenderPayda();
            }
        };
        var refresh = Ui.Button("Projeleri yenile", async () => { await service.LoadProjectsAsync(); RenderPayda(); }, small: true);
        var projectStatus = service.Config is null && !string.IsNullOrWhiteSpace(service.Message)
            ? service.Message : service.Config is null ? "Payda’da kullandığın projeyi seç."
            : $"Proje: {service.Config.Name} · {service.Config.Accounts.Count} hesap · {service.Config.Banks.Count} banka";
        page.Children.Add(Section("Payda", projectStatus, account, Ui.Row(8, Ui.Caption("Proje"), projectBox, refresh)));

        if (service.Config is { } config)
        {
            var mapping = new StackPanel();
            var windows = shell.SeenWindows.ToList();
            if (windows.Count == 0) mapping.Children.Add(Ui.Caption("WhatsApp ya da Ferdium’da bir sohbet aç; pencere burada görünür ve Payda hesabıyla eşlenir.", wrap: true));
            foreach (var (key, label) in windows)
            {
                var current = service.Settings.AccountMap.GetValueOrDefault(key);
                var auto = current is null ? service.AccountFor(new ChatIdentity(key.Split('|')[0], label, AccountTitle(key), IntPtr.Zero, null, null)) : null;
                var options = new List<string> { auto is null ? "— eşlenmedi —" : $"Otomatik: {auto}" };
                options.AddRange(config.Accounts);
                var combo = Ui.Combo(options, current ?? options[0], v => service.MapAccount(key, config.Accounts.Contains(v) ? v : null), 220);
                var row = new DockPanel();
                DockPanel.SetDock(combo, Dock.Right);
                row.Children.Add(combo);
                var name = Ui.Text(label, 13);
                name.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(name);
                Ui.Add(mapping, row, 6);
            }
            page.Children.Add(Section("Hesap eşleme", "Hangi sohbet penceresi hangi Payda hesabı? Ferdium’da servis adı hesap adıyla aynıysa kendiliğinden eşlenir.", mapping));

            // Formdaki seçenekler Payda'nın aynası (Mac'teki "Formdaki seçenekler Payda'dan gelir" ile aynı): yalnız gösterilir.
            var mirror = new StackPanel();
            void MirrorLine(string title, IReadOnlyList<string> values)
            {
                var line = new DockPanel();
                var head = Ui.Text(title, 11.5, FontWeights.SemiBold, Ui.Secondary);
                head.Width = 130;
                DockPanel.SetDock(head, Dock.Left);
                line.Children.Add(head);
                line.Children.Add(values.Count == 0 ? Ui.Text("Payda’da tanımlı değil", 11.5, color: Ui.Orange)
                    : Ui.Text(string.Join(" · ", values), 11.5, wrap: true));
                Ui.Add(mirror, line, 4);
            }
            MirrorLine("Aldı · ne aldı", service.SaleOptions);
            MirrorLine("Almadı · ne istedi", service.TouchOptions.Select(o => o.Label).ToList());
            MirrorLine("Banka", ["Görmedi", .. config.Banks]);
            MirrorLine("Fiyat listesi", [PaydaProjectConfig.NotShown, .. config.PriceListTitles]);
            MirrorLine("Üslup (satışta)", config.Tones);
            page.Children.Add(Section("Formdaki seçenekler Payda’dan gelir",
                "Değiştirmek için Payda → Ayarlar. Gözcü ayrı liste tutmaz; Payda’da olmayan seçenek göstermez.", mirror));

            var s = service.Settings;
            var minutes = new ComboBox { Width = 90 };
            foreach (var t in new[] { "20:00", "21:00", "22:00", "22:30", "23:00", "23:30", "23:45" }) minutes.Items.Add(t);
            minutes.SelectedItem = $"{s.EndOfDayMinutes / 60:00}:{s.EndOfDayMinutes % 60:00}";
            if (minutes.SelectedItem is null) minutes.SelectedItem = "23:30";
            minutes.SelectionChanged += (_, _) =>
            {
                if (minutes.SelectedItem is string t && TimeSpan.TryParse(t, out var span)) { s.EndOfDayMinutes = (int)span.TotalMinutes; s.Save(); }
            };
            page.Children.Add(Section("Müşteri kartı",
                "Ekranın köşesinde durur, sohbetten çıkınca da kalır; odak çalmaz. Üstündeki çizgiden sürükleyerek taşı (köşeye yaklaşınca oturur, yeri hatırlanır); × o sohbet için gizler.",
                Ui.Row(8, Ui.Check("Müşteri kartını göster", s.ShowCustomerCard, v => { s.ShowCustomerCard = v; s.Save(); shell.UpdateCard(); }),
                    Ui.Button("Sağ üst köşeye al", shell.ResetCardPlace, small: true)),
                Ui.Check("Sohbet listesinde işaretler", s.ShowListBadges, service.SetListBadgesEnabled),
                Ui.Caption("Yeşil Müşteri · N (alımı var) · Turuncu Boş yapıyor (görüşüldü, almadı) · Kırmızı ENGELLE / Engelli · Mavi Yeni (Payda’da kaydı yok) · Mor ✎ bugün yazıştın ama Payda’ya girilmedi.", wrap: true),
                Ui.Check("Yazdıklarımdan ipucu topla (banka → IBAN, fiyat → liste, tutar)", s.CollectHints, v => { s.CollectHints = v; s.Save(); }),
                Ui.Check("Telegram’da Bilgi sütununu bir kez aç (kullanıcı adı oradan okunur)", s.TelegramInfo, v => { s.TelegramInfo = v; s.TelegramInfoOpened = false; s.Save(); }),
                Ui.Check("Canlı yenileme (ekip kayıt girince kart 20 sn içinde tazelenir)", s.LiveRefresh, v => { s.LiveRefresh = v; s.Save(); }),
                Ui.Row(8, Ui.Check("Gün sonu “doldurulmadı” hatırlatması", s.EndOfDay, v => { s.EndOfDay = v; s.Save(); }), minutes),
                Ui.Caption(service.UnfilledPhones.Count == 0 ? "Bugün Payda’ya girilmemiş sohbet yok." : $"Bugün Payda’ya girilmemiş {service.UnfilledPhones.Count} sohbet var.")));

            // Numara yanlış/eksik okunursa: son okumanın maskeli özeti (numaranın yalnız son 2 rakamı) — kopyalayıp gönderilebilir.
            string ReadingDiagnostics() =>
                $"Gözcü {Updater.CurrentVersion} · Windows {Environment.OSVersion.Version} · {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}" +
                $"\nBaşlık: {ChatReader.LastTrace}\nListe: {ChatReader.LastListTrace}";
            page.Children.Add(Section("Okuma tanısı", "Sohbeti açıp Kopyala’ya bas. Tanı başlık ve liste sürelerini gösterir; mesaj içeriği içermez.",
                Ui.Caption(ReadingDiagnostics(), wrap: true),
                Ui.Row(8, Ui.Button("Kopyala", () => { try { Clipboard.SetText(ReadingDiagnostics()); } catch { } }, small: true),
                    Ui.Button("Tanı paketi (3 sn içinde WhatsApp’a tıkla)", () => _ = DiagnosticPackAsync(), small: true,
                        tip: "3 sn sonra öndeki sohbet penceresinin YAPISINI masaüstüne Gozcu-tani.txt olarak yazar ve panoya kopyalar. Metinler maskelidir: numara, ad, mesaj içermez."))));

            page.Children.Add(Section("Hazır metinler", "Payda’daki ortak metinler (IBAN, fiyat listesi). Kartta Kopyala ile ya da kısayolla kullan.",
                new ImportContent(service, replies, null, compact: true)));

            var reminders = new StackPanel();
            if (service.Reminders.Count == 0) reminders.Children.Add(Ui.Caption("Açık hatırlatman yok. Karttaki saat düğmesinden eklenir; bildirim yalnız sana gelir."));
            foreach (var r in service.Reminders)
            {
                var row = new DockPanel();
                var done = Ui.Button("Tamamlandı", () => _ = service.CompleteReminderAsync(r.Id), small: true);
                DockPanel.SetDock(done, Dock.Right);
                row.Children.Add(done);
                row.Children.Add(Ui.Text($"{r.Note} · {Ui.Ago(r.Due)}" + (r.Account.Length > 0 ? $" · {r.Account}" : "") + (r.Phone.Length > 0 ? " · " + PaydaPhone.Mask(r.Phone) : ""), 13));
                Ui.Add(reminders, row, 6);
            }
            page.Children.Add(Section("Hatırlatmalarım", null, reminders));

            var voice = new StackPanel();
            if (service.VoiceAliases is null) Ui.Add(voice, Ui.Button("Sesleri yükle", () => _ = service.LoadVoicesAsync(), small: true), 0);
            else
            {
                if (service.VoiceStatus.Length > 0) Ui.Add(voice, Ui.Text(service.VoiceStatus, 12, color: Ui.Orange, wrap: true), 0);
                if (service.VoiceAliases.Count > 0)
                {
                    Ui.Add(voice, Ui.Caption("Payda’daki sesler: " + string.Join(", ", service.VoiceAliases)), 0);
                    foreach (var acc in config.Accounts)
                    {
                        var picked = service.VoiceAlias(acc);
                        var combo = Ui.Combo(service.VoiceAliases, picked, a => service.SetVoiceOverride(acc, a), 180);
                        Ui.Add(voice, Ui.Row(8, Ui.Text(acc, 13), combo), 6);
                    }
                }
                Ui.Add(voice, Ui.Button(Ui.IconLabel("", "Ses üret…"), () => shell.OpenVoice(), small: true), 8);
            }
            page.Children.Add(Section("Ses", "Tek ses varsa her hesapta o kullanılır; ses adı hesap adıyla aynıysa hesap kendi sesini alır.", voice));
        }
        if (service.Message.Length > 0) page.Children.Add(Ui.Caption(service.Message, wrap: true));
        paydaHost.Content = page;
    }

    static string AccountTitle(string mapKey)
    {
        var parts = mapKey.Split('|');
        return parts.Length > 1 && parts[1].Length > 0 ? $"Ferdium - {parts[1]} - WhatsApp" : "";
    }

    /// <summary>3 sn bekler (kullanıcı WhatsApp'a tıklar), öndeki pencerenin maskeli yapısını masaüstüne yazar ve panoya koyar.</summary>
    async Task DiagnosticPackAsync()
    {
        service.Message = "Tanı paketi: 3 sn içinde WhatsApp / Ferdium penceresine tıkla…";
        RenderPayda();
        await Task.Delay(3000);
        var hwnd = Native.GetForegroundWindow();
        var text = await Task.Run(() => ChatDiagnostics.Dump(hwnd));
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Gozcu-tani.txt");
        try { File.WriteAllText(path, text); } catch { }
        try { Clipboard.SetText(text); } catch { }
        service.Message = $"Tanı paketi hazır: masaüstünde Gozcu-tani.txt (panoya da kopyalandı). Numara/ad/mesaj içermez.";
        RenderPayda();
    }
}
