using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// `Gozcu.exe --self-test &lt;klasör&gt;`: Windows'ta (GitHub'ın Windows makinesinde) uygulamanın kendisini sınar.
/// Ağa çıkmaz, kullanıcının ayarlarına/panosuna/başlangıç kaydına kalıcı dokunmaz. Sonuç: klasör\sinama.txt + PNG'ler.
/// </summary>
public static partial class SelfTest
{
    sealed class Report
    {
        public readonly List<string> Lines = [];
        public int Failures;
        public void Check(bool ok, string name, string detail = "")
        {
            if (!ok) Failures++;
            Lines.Add($"{(ok ? "✓" : "✗")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
        }
        public void Note(string text) => Lines.Add("• " + text);
    }

    static Timer? watchdog;

    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        AppPaths.Root = Path.Combine(directory, "veri");
        AppPaths.VoiceFolderOverride = Path.Combine(directory, "ses");
        var report = new Report();
        // Bekçi: bir adım takılırsa (ör. masaüstü yok) sınama sonsuza dek beklemesin; o ana kadarki sonuç yazılır.
        watchdog = new Timer(_ =>
        {
            try
            {
                File.WriteAllText(Path.Combine(directory, "sinama.txt"), string.Join(Environment.NewLine, report.Lines)
                    + Environment.NewLine + "WINDOWS SINAMASI: ZAMAN AŞIMI (360 sn)" + Environment.NewLine, new UTF8Encoding(true));
            }
            catch { }
            Environment.Exit(2);
        }, null, TimeSpan.FromSeconds(360), Timeout.InfiniteTimeSpan);
        var app = Program.CreateApplication();
        app.Startup += async (_, _) =>
        {
            try { await RunAll(report, directory); }
            catch (Exception e) { report.Check(false, "sınama beklenmedik biçimde durdu", e.ToString()); }
            File.WriteAllText(Path.Combine(directory, "sinama.txt"),
                string.Join(Environment.NewLine, report.Lines) + Environment.NewLine +
                (report.Failures == 0 ? "WINDOWS SINAMASI GEÇTİ" : $"WINDOWS SINAMASI: {report.Failures} BAŞARISIZ") + Environment.NewLine,
                new UTF8Encoding(true));
            app.Shutdown(report.Failures == 0 ? 0 : 1);
        };
        return app.Run();
    }

    static async Task RunAll(Report r, string dir)
    {
        r.Note($"Windows {Environment.OSVersion.Version} · .NET {Environment.Version} · ekran {SystemParameters.PrimaryScreenWidth}x{SystemParameters.PrimaryScreenHeight}");

        // 1) Ayarlar ve şifreli oturum
        var settings = new AppSettings { ProjectId = "p1", CardPlacement = new CardPlacement(CardCorner.BottomLeft, 40, 90, @"\\.\DISPLAY2") };
        settings.AccountMap["ferdium|Mia"] = "Mia";
        settings.Save();
        var loaded = AppSettings.Load();
        r.Check(loaded.ProjectId == "p1" && loaded.AccountMap["ferdium|Mia"] == "Mia" && loaded.CardPlacement == settings.CardPlacement, "ayarlar yazıldı ve okundu");
        var store = new DpapiSessionStore();
        store.Save("payda-live", "gizli-oturum");
        var raw = File.ReadAllBytes(AppPaths.Session);
        r.Check(store.Load("payda-live") == "gizli-oturum" && !Encoding.UTF8.GetString(raw).Contains("gizli-oturum"),
            "oturum DPAPI ile şifreli saklanıyor (dosyada düz metin yok)");
        store.Delete("payda-live");
        r.Check(store.Load("payda-live") is null, "çıkışta oturum silindi");

        // 2) Oturum açılınca başlatma (sınama adıyla; sonunda silinir)
        Autostart.ValueName = "GozcuSinama";
        try
        {
            Autostart.Set(true);
            var value = Autostart.CurrentValue() ?? "";
            r.Check(Autostart.IsEnabled && value.Contains("--tray") && value.Contains(Environment.ProcessPath ?? "?"), "başlangıç kaydı yazıldı", value);
            Autostart.Set(false);
            r.Check(!Autostart.IsEnabled, "başlangıç kaydı kaldırıldı");
        }
        finally { Autostart.ValueName = "Gözcü"; }

        // 3) Sahte sohbet penceresinden başlık numarası (UI Automation)
        ChatReader.ExtraChatWindow = (_, title) => title.Contains("Gözcü sınama");
        var (chatWindow, header, input) = FakeChatWindow();
        chatWindow.Show();
        var hwnd = new WindowInteropHelper(chatWindow).Handle;
        await Task.Delay(700);
        var chat = await Task.Run(() => ChatReader.Read(hwnd));
        r.Check(chat?.Phone == "+41791234567", "UIA: başlıktaki numara okundu, listedeki ve mesajdaki numaralar karışmadı", chat?.Phone ?? "okunamadı");
        header.Children.Clear();
        header.Children.Add(new Button { Content = "Anna Müller, çevrimiçi" });
        await Task.Delay(300);
        chat = await Task.Run(() => ChatReader.Read(hwnd));
        r.Check(chat?.Phone is null && chat?.ChatName == "Anna Müller", "UIA: rehberde kayıtlı kişide ad okundu", chat?.ChatName ?? "-");
        header.Children.Clear();
        header.Children.Add(new TextBlock { Text = "+41 79 123 45 67" });
        header.Children.Add(new TextBlock { Text = "+41 76 555 44 33", Margin = new Thickness(20, 0, 0, 0) });
        await Task.Delay(300);
        chat = await Task.Run(() => ChatReader.Read(hwnd));
        r.Check(chat is not null && chat.Phone is null, "UIA: şeritte iki farklı numara → yanlış kişi yerine boş");
        header.Children.Clear();
        header.Children.Add(new TextBlock { Text = "‪+41 79 123 45 67‬", FontSize = 16, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = "çevrimiçi", Margin = new Thickness(12, 0, 0, 0) });

        // 4) Hazır Yanıtlar: gerçek klavye olaylarıyla genişletme (kanca + SendInput + pano geri koyma)
        await ExpansionTest(r, chatWindow, input);

        // 4b) Noktalama düzeltici: gerçek genel kısayol (RegisterHotKey) + Ctrl+C/Ctrl+V ile seçili metin, pano geri
        await SentenceTest(r, chatWindow, input);

        // 4c) Araçlar birlikte: ortak giriş katmanı, tuş bekletme, pano kapısı, OtoTıklayıcı canlı, çakışmalar, ffmpeg iş nesnesi
        await UyumTest(r, dir);

        // 5) Payda istek biçimi (sahte Payda; ağ yok): görüşme varsayılanları, Cam istiyor, Dolandırıcı; güncelleme (sahte GitHub)
        var ocr = await Task.Run(async () =>
        {
            using var test = new System.Drawing.Bitmap(500, 75);
            using var pen = System.Drawing.Graphics.FromImage(test);
            using var font = new System.Drawing.Font("Segoe UI", 27, System.Drawing.FontStyle.Regular);
            pen.Clear(System.Drawing.Color.White);
            pen.DrawString("+41 79 841 79 53", font, System.Drawing.Brushes.Black, 8, 8);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await HeaderOcr.RecognizeAsync(test, timeout.Token);
        });
        r.Check(ocr == "+41798417953", "Windows OCR sentetik başlıktaki numarayı okudu");
        var label = new TextBlock { Text = "+41 79 841 79 53", FontSize = 32, Margin = new Thickness(8),
            Foreground = Brushes.Black, Background = Brushes.White };
        var ocrWindow = new Window { Width = 540, Height = 100, WindowStyle = WindowStyle.None, Topmost = true,
            Background = Brushes.White, Content = label, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        ocrWindow.Show();
        try
        {
            ocrWindow.Activate();
            await Task.Delay(300);
            var origin = label.PointToScreen(new Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(label);
            var region = new Rect(origin.X, origin.Y, label.ActualWidth * dpi.DpiScaleX, label.ActualHeight * dpi.DpiScaleY);
            var ocrHwnd = new WindowInteropHelper(ocrWindow).Handle;
            var captured = await HeaderOcr.SuggestAsync(ocrHwnd, region, () => true);
            r.Check(captured == "+41798417953", "Öndeki pencerenin seçilen şeridi yakalanıp OCR ile okundu");
            r.Check(await HeaderOcr.SuggestAsync(ocrHwnd, region, () => false) is null, "Eski okuma isteğinde OCR önerisi kullanılmadı");
        }
        finally { ocrWindow.Close(); }

        await ServiceTest(r);
        await PaydaFlowTest(r);
        await UpdaterTest(r, dir);

        // 6) Kart yeri: gerçek pencerede köşeye bağlı yerleşim, büyüyünce köşe sabit, sürükle-bırak
        await PlacementTest(r);

        // 6a) Ekran Çeviri aracı: gerçek GitHub sürümü indirilir, SHA-256 doğrulanır, başlatılır, kapatılır
        await EkranCeviriTest(r, dir);

        await AccessTest(r, dir);
        await VideoTest(r, dir);
        await DesktopToolsTest(r, dir);

        // 6b) WhatsApp Web kopyası (Edge, gerçek Chromium erişilebilirliği): başlık numarası, kayıtlı kişi, liste satırları ve işaretleri
        RowNameTest(r);
        await WebChatTest(r, dir);

        // 7) Ekranlar: ağsız örnek veriyle çizilir (PNG) ve masaüstü görüntüsü
        await Previews(r, dir, chatWindow);
        chatWindow.Close();

        // 8) Ferdium'da 5 WhatsApp hesabı (sahibin kurulumu): Electron ile birebir yapı kopyası
        NameMemoryTest(r);
        await TelegramDesktopTest(r, dir);
        await FerdiumTelegramTest(r);
        await FerdiumTest(r, dir);
        await RaporTest(r, dir);
        await KaynakTest(r);

        // 9) Gerçek WhatsApp masaüstü (WinUI 3 + WebView2): sayfa WebView2'nin kendi penceresinde
        await WhatsAppDesktopTest(r);
    }

    /// <summary>
    /// Sahip: kart hep bir köşede dursun, yer değiştirip durmasın, elle taşınabilsin. Gerçek pencere + gerçek ekranla:
    /// alt köşede kart büyüyünce alt kenarı yerinde kalır (yukarı uzar), küçülünce geri döner; köşeye yakın bırakılan kart
    /// köşeye oturur ve kaydedilir; ortaya bırakılan kart orada kalır.
    /// </summary>
    static async Task PlacementTest(Report r)
    {
        var card = new CardWindow(PreviewService(false)) { Placement = new CardPlacement(CardCorner.BottomRight, 12, 12, null) };
        CardPlacement? saved = null;
        card.PlacementChanged = p => saved = p;
        card.Show();
        card.Place();
        await Task.Delay(500);
        var hwnd = new WindowInteropHelper(card).Handle;
        var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        var inset = 8 * Native.GetDpiForWindow(hwnd) / 96.0;
        Native.RECT Rect() { Native.GetWindowRect(hwnd, out var rc); return rc; }
        static string Show(Native.RECT rc) => $"{rc.Left},{rc.Top} → {rc.Right},{rc.Bottom}";
        static bool Near(double a, double b) => Math.Abs(a - b) <= 2;
        var before = Rect();
        r.Check(Near(before.Right - inset, area.Right - 12) && Near(before.Bottom - inset, area.Bottom - 12),
            "kart sağ alt köşede (12 px pay)", $"{Show(before)} · alan {area}");

        card.ToggleVoice();
        await Task.Delay(700);
        var grown = Rect();
        var fits = grown.Bottom - grown.Top - 2 * inset <= area.Height - 12;
        r.Check(grown.Bottom - grown.Top > before.Bottom - before.Top + 40
                && (fits ? Near(grown.Bottom, before.Bottom) && grown.Top < before.Top : Near(grown.Top + inset, area.Top)),
            "ses bölümü açılınca kart yukarı uzar, alt kenarı yerinde (ekrandan uzunsa üstü görünür)", $"{Show(before)} → {Show(grown)}");
        card.ToggleVoice();
        await Task.Delay(700);
        var shrunk = Rect();
        r.Check(Near(shrunk.Top, before.Top) && Near(shrunk.Bottom, before.Bottom), "ses kapanınca kart eski yerine döner", Show(shrunk));

        const uint flags = Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE;
        Native.SetWindowPos(hwnd, IntPtr.Zero, area.Left + 20, area.Top + 25, 0, 0, flags);
        card.SavePlacement();
        await Task.Delay(300);
        var snapped = Rect();
        r.Check(saved is { Corner: CardCorner.TopLeft, Dx: 12.0, Dy: 12.0 } && Near(snapped.Left + inset, area.Left + 12) && Near(snapped.Top + inset, area.Top + 12),
            "köşeye yakın bırakılan kart köşeye oturur ve kaydedilir", $"{saved} · {Show(snapped)}");

        Native.SetWindowPos(hwnd, IntPtr.Zero, area.Left + 200, area.Top + 100, 0, 0, flags);
        card.SavePlacement();
        await Task.Delay(300);
        var free = Rect();
        r.Check(Near(free.Left, area.Left + 200) && Near(free.Top, area.Top + 100), "ortaya bırakılan kart orada kalır", $"{saved} · {Show(free)}");
        card.Close();
    }

    /// <summary>
    /// WhatsApp Windows uygulaması, Ferdium ve tarayıcıdaki WhatsApp Web aynı sayfadır (Chromium). Kopya sayfa Edge'in
    /// uygulama penceresinde açılır ve GERÇEK Chromium UI Automation ağacından okunur:
    /// 1) başlıkta numara → o numara (başlığın hemen altındaki mesajdaki başka numara değil),
    /// 2) kayıtlı kişi (başlıkta ad) → numara YOK, ad var (mesajdaki numara alınmaz — eski sürümün "yanlış numara" hatası),
    /// 3) sohbet listesinin satırları (numara + saat/gün; adlı satır atlanır),
    /// 4) liste işaretleri katmanı satırların üstüne çizilir (ekran görüntüsü: liste-isaretleri.png).
    /// </summary>
    /// <summary>Sohbet satırının adından numara ve saat: saat/tarih numaraya EKLENMEZ (eski hata: "…13" yerine "…14").</summary>
    static void RowNameTest(Report r)
    {
        var cases = new (string Name, string? Phone, string? Time)[]
        {
            ("\u202A+41 79 666 40 13\u202C 14:02 oke", "+41796664013", "14:02"),
            ("+41 79 666 40 13 14:02 oke", "+41796664013", "14:02"),
            ("+41 79 256 53 46 12.11.2026 Bu mesaj silindi", "+41792565346", "12.11.2026"),
            ("+90 505 995 58 41 dün Fotoğraf", "+905059955841", "dün"),
            ("\u202A+41 78 679 98 01\u202C 09:15 Wie gehts babe", "+41786799801", "09:15"),
            ("Anna Müller Perşembe Trinkgeld", null, null),
        };
        var wrong = cases.Where(c => ChatReader.RowFromName(c.Name) != (c.Phone, c.Time))
            .Select(c => $"{c.Name.Replace("\u202A", "").Replace("\u202C", "")} → {ChatReader.RowFromName(c.Name)}").ToList();
        r.Check(wrong.Count == 0, "liste satırı adından numara ve saat doğru ayrılır (saat numaraya eklenmez)", string.Join(" | ", wrong));
        r.Check(ChatReader.LeadingPhone("+41 79 841 79 53 çevrimiçi") == "+41798417953" && ChatReader.WithoutStatus("Anna Müller son görülme bugün 14:02") == "Anna Müller",
            "başlık düğmesinin adından numara / kişi adı");
    }

    static async Task WebChatTest(Report r, string dir)
    {
        var edge = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) }
            .Select(p => Path.Combine(p, "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);
        if (edge is null) { r.Check(false, "WhatsApp Web kopyası: Edge bulunamadı"); return; }
        var work = Path.Combine(Path.GetTempPath(), "gozcu-wa-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        var page = Path.Combine(work, "wa.html");
        await using (var res = typeof(SelfTest).Assembly.GetManifestResourceStream("wa-sinama.html")!)
        await using (var file = File.Create(page)) await res.CopyToAsync(file);
        var started = DateTime.Now;

        IntPtr FindEdge()
        {
            foreach (var p in Process.GetProcessesByName("msedge"))
            {
                try
                {
                    p.Refresh();
                    if (p.MainWindowHandle != IntPtr.Zero && Native.WindowTitle(p.MainWindowHandle).Contains("WhatsApp", StringComparison.OrdinalIgnoreCase)) return p.MainWindowHandle;
                }
                catch { }
            }
            return IntPtr.Zero;
        }
        void CloseEdge()
        {
            foreach (var p in Process.GetProcessesByName("msedge"))
                try { if (p.StartTime >= started.AddSeconds(-2)) p.Kill(true); } catch { }
        }
        async Task<IntPtr> Open(string hash, bool force)
        {
            CloseEdge();
            await Task.Delay(600);
            var args = $"--user-data-dir=\"{Path.Combine(work, "profil")}\" --no-first-run --no-default-browser-check --disable-sync " +
                       "--window-position=0,0 --window-size=1280,820 " + (force ? "--force-renderer-accessibility " : "") +
                       $"--app=\"{new Uri(page).AbsoluteUri}{hash}\"";
            Process.Start(new ProcessStartInfo(edge, args) { UseShellExecute = false });
            for (var i = 0; i < 60; i++)
            {
                await Task.Delay(250);
                if (FindEdge() is var hwnd && hwnd != IntPtr.Zero) return hwnd;
            }
            return IntPtr.Zero;
        }
        static async Task<(string? Phone, string? Name)> ReadUntil(IntPtr hwnd, Func<(string? Phone, string? Name), bool> done)
        {
            (string? Phone, string? Name) last = (null, null);
            for (var i = 0; i < 48; i++)
            {
                try { last = await Task.Run(() => ChatReader.ReadHeader(hwnd)); } catch { }
                if (done(last)) return last;
                await Task.Delay(250);
            }
            return last;
        }
        static string Canon(string? phone) => phone is null ? "" : PaydaPhone.Canonical(phone);

        try
        {
            // 1) Kayıtsız kişi: başlıkta numara.
            var force = false;
            var hwnd = await Open("#kayitsiz", force);
            r.Check(hwnd != IntPtr.Zero, "Edge'de WhatsApp Web kopyası açıldı", Native.WindowTitle(hwnd));
            if (hwnd == IntPtr.Zero) return;
            r.Check(ChatReader.ChatApp(hwnd) is { App: "WhatsApp Web" }, "tarayıcıdaki WhatsApp penceresi sohbet uygulaması sayıldı");
            var unsaved = await ReadUntil(hwnd, h => h.Phone is not null);
            if (unsaved.Phone is null)
            {
                r.Note("Edge erişilebilirliği kendiliğinden açılmadı; --force-renderer-accessibility ile yeniden deneniyor · " + ChatReader.LastTrace);
                force = true;
                hwnd = await Open("#kayitsiz", force);
                unsaved = await ReadUntil(hwnd, h => h.Phone is not null);
            }
            r.Check(Canon(unsaved.Phone) == Canon("+41 79 841 79 53"), "başlıktaki numara okundu (mesajdaki başka numara değil)", ChatReader.LastTrace);
            // Hız (sahip: "Mac'teki performansta çalışmalı"): ağaç taranmadan, birkaç noktadan.
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < 5; i++) await Task.Run(() => ChatReader.ReadHeader(hwnd));
            var headerMs = watch.ElapsedMilliseconds / 5;
            r.Check(headerMs < 250 && ChatReader.LastTrace.Contains("hızlı yol"), "başlık hızlı okunuyor (tam tarama yok)", $"ortalama {headerMs} ms · {ChatReader.LastTrace}");

            // 3) Liste satırları
            (Rect Window, List<ChatListRow> Rows)? list = null;
            for (var i = 0; i < 20 && (list?.Rows.Count ?? 0) < 5; i++) { list = await Task.Run(() => ChatReader.ListRows(hwnd)); await Task.Delay(200); }
            var rows = list?.Rows ?? [];
            var expected = new[] { "+41 78 907 03 82", "+41 79 666 40 13", "+90 505 995 58 41", "+41 79 256 53 46", "+41 78 679 98 01" }.Select(Canon).ToList();
            var listWatch = Stopwatch.StartNew();
            var complete = true;
            for (var i = 0; i < 3; i++)
            {
                var repeated = await Task.Run(() => ChatReader.ListRows(hwnd));
                complete &= repeated is { } read && read.Rows.Select(x => Canon(x.Phone)).SequenceEqual(expected);
            }
            var listMs = listWatch.ElapsedMilliseconds / 3;
            r.Check(listMs < 700, "görünen sohbet listesi 700 ms altında okunuyor", $"ortalama {listMs} ms · {ChatReader.LastListTrace}");
            r.Check(complete, "ardışık liste okumalarında numaralı satırlar kaybolmuyor", ChatReader.LastListTrace);
            r.Check(rows.Select(x => Canon(x.Phone)).SequenceEqual(expected), "sohbet listesi: 5 numaralı satır sırasıyla (adlı satır atlandı)",
                string.Join(", ", rows.Select(x => $"…{x.Phone[^2..]} {x.Time} {(int)x.Frame.Height}px")) + " · " + ChatReader.LastListTrace);
            r.Check(rows.Count == 5 && rows[1].Time == "14:02" && rows[2].Time == "dün" && rows[0].Time == "Cuma", "satırların saat/gün bilgisi okundu",
                string.Join(", ", rows.Select(x => x.Time ?? "-")));

            // 4) Liste işaretleri katmanı (ağsız: durumlar elle verilir)
            if (list is { } l && rows.Count > 0)
            {
                var service = PreviewService(false);
                var statuses = new[] { new PaydaListStatus(ListStatusKind.Customer, 3), new PaydaListStatus(ListStatusKind.New),
                    new PaydaListStatus(ListStatusKind.TimeWaster, 1), new PaydaListStatus(ListStatusKind.Customer, 1), new PaydaListStatus(ListStatusKind.BlockSuggested, 2) };
                for (var i = 0; i < rows.Count && i < statuses.Length; i++) service.SetListEntryForPreview(rows[i].Phone, statuses[i], null);
                var overlay = new ListOverlay(service, () => true);
                // Çift etiket hatası: aynı numaranın satır İÇİNDEKİ bir parçası da okunursa yine TEK etiket çizilmeli.
                var first = rows[0].Frame;
                var phantom = new ChatListRow(rows[0].Phone, new Rect(first.X + 77, first.Y + 12, first.Width - 120, 24), null);
                r.Check(ChatReader.IsNestedRow(phantom.Frame, rows.Select(x => x.Frame).Append(phantom.Frame).ToList(), 1)
                        && !rows.Any(x => ChatReader.IsNestedRow(x.Frame, rows.Select(y => y.Frame).Append(phantom.Frame).ToList(), 1)),
                    "satır içindeki parça ayrı satır sayılmaz (çift etiket yok)");
                l = (l.Window, rows.Append(phantom).ToList());
                overlay.Apply(hwnd, l);
                await Task.Delay(700);
                var overlayHwnd = new WindowInteropHelper(overlay).Handle;
                Native.GetWindowRect(overlayHwnd, out var orc);
                r.Check(overlay.IsVisible && overlay.BadgeCount == Math.Min(rows.Count, statuses.Length)
                        && Math.Abs(orc.Left - l.Window.X) <= 2 && Math.Abs(orc.Top - l.Window.Y) <= 2,
                    "liste işaretleri satırların üstüne çizildi (tıklamayı geçiren katman)", $"{overlay.BadgeCount} işaret · katman {orc.Left},{orc.Top}");
                try
                {
                    var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                    using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
                    using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
                    bitmap.Save(Path.Combine(dir, "liste-isaretleri.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                catch (Exception e) { r.Note("liste görüntüsü alınamadı: " + e.Message); }
                overlay.Close();
            }

            // 2) Kayıtlı kişi: başlıkta ad; başlığın altındaki mesajda numara var ama ALINMAMALI.
            hwnd = await Open("#kayitli", force);
            var saved = await ReadUntil(hwnd, h => h.Name is not null || h.Phone is not null);
            // Tanı paketi: yapı var, numara/ad/mesaj YOK (maskeli)
            var dump = await Task.Run(() => ChatDiagnostics.Dump(hwnd));
            try { File.WriteAllText(Path.Combine(dir, "tani-paketi.txt"), dump); } catch { }
            r.Check(dump.Contains("açık sayfa") && dump.Contains("--- ağaç") && !dump.Contains("Anna") && !dump.Contains("Müller")
                    && !dump.Contains("79 841") && !dump.Contains("76 111") && !dump.Contains("Merhaba"),
                "tanı paketi yapıyı yazdı, numara/ad/mesaj içermiyor", $"{dump.Length} karakter");
            r.Check(saved.Phone is null && saved.Name == "Anna Müller", "kayıtlı kişi: numara yok, ad okundu (mesajdaki numara alınmadı)",
                $"numara {(saved.Phone is null ? "yok" : "…" + saved.Phone[^2..])} · ad {saved.Name ?? "yok"} · {ChatReader.LastTrace}");
        }
        finally
        {
            CloseEdge();
            try { Directory.Delete(work, true); } catch { }
        }
    }

    static (Window Window, StackPanel Header, TextBox Input) FakeChatWindow()
    {
        var window = new Window { Title = "WhatsApp — Gözcü sınama", Width = 680, Height = 600, Left = 12, Top = 30, Background = Brushes.White };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.3, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.7, GridUnitType.Star) });
        var list = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF2, 0xF5)) };
        foreach (var n in new[] { "+41 76 000 00 01", "+41 76 000 00 02", "Anna Müller" })
            list.Children.Add(new TextBlock { Text = n, Margin = new Thickness(12, 14, 0, 0), FontSize = 14 });
        grid.Children.Add(list);
        var right = new DockPanel();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 18, 0, 0), Height = 40 };
        header.Children.Add(new TextBlock { Text = "‪+41 79 123 45 67‬", FontSize = 16, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = "çevrimiçi", Margin = new Thickness(12, 0, 0, 0) });
        DockPanel.SetDock(header, Dock.Top);
        right.Children.Add(header);
        var input = new TextBox { Margin = new Thickness(16), FontSize = 15, Height = 36 };
        DockPanel.SetDock(input, Dock.Bottom);
        right.Children.Add(input);
        right.Children.Add(new TextBlock { Text = "Merhaba, numaram +41 76 999 99 99", Margin = new Thickness(16, 220, 0, 0) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        window.Content = grid;
        return (window, header, input);
    }

    static async Task ExpansionTest(Report r, Window window, TextBox input)
    {
        var keyboard = new KeyboardWatcher(window.Dispatcher) { AllowOwnProcess = true };
        var reply = new ReadyReply { Label = "Ziraat IBAN", Abbreviation = "/zir", Content = "Ziraat TR00 0000 0000" };
        keyboard.Update([reply]);
        var matched = 0;
        keyboard.Matched += async (match, _) => { matched++; await Expander.ExpandAsync(match, keyboard); };
        if (!keyboard.Install()) { r.Check(false, "klavye kancası kurulamadı"); return; }
        try
        {
            ClipboardSnapshot.TrySetText("önceki pano");
            var hwnd = new WindowInteropHelper(window).Handle;
            Native.Tap(Native.VK_SHIFT);   // öne alma izni için bir girdi olayı (Alt, WPF'te erişim tuşu kipine sokuyordu)
            Native.SetForegroundWindow(hwnd);
            window.Activate();
            input.Focus();
            await Task.Delay(400);
            if (Native.GetForegroundWindow() != hwnd)
            {
                r.Note("Hazır Yanıtlar canlı sınaması ATLANDI: bu makinede pencere öne alınamadı (etkileşimli masaüstü yok).");
                return;
            }
            Native.TypeText("merhaba /zir", mark: false);
            for (var i = 0; i < 40 && input.Text != "merhaba Ziraat TR00 0000 0000"; i++) await Task.Delay(100);
            r.Check(input.Text == "merhaba Ziraat TR00 0000 0000", "Hazır Yanıtlar: “/zir” yazılınca metin yerine kondu", $"kutuda: “{input.Text}”, eşleşme {matched}");
            await Task.Delay(700);
            var restored = "";
            try { restored = Clipboard.GetText(); } catch { }
            r.Check(restored == "önceki pano", "Hazır Yanıtlar: pano eski hâline döndü", $"panoda: “{restored}”");
            input.Text = "";
            Native.TypeText("a/zir", mark: false);
            await Task.Delay(800);
            r.Check(input.Text == "a/zir", "Hazır Yanıtlar: kelime içinde tetiklenmedi", input.Text);
        }
        finally { keyboard.Dispose(); }
    }

    static async Task SentenceTest(Report r, Window window, TextBox input)
    {
        using var fixer = new SentenceFixer();
        var problem = fixer.Apply(true, Shortcut.Default);
        r.Check(problem is null && fixer.Active == Shortcut.Default, $"noktalama: genel kısayol kaydedildi ({Shortcut.Default})", problem ?? "");
        if (problem is not null) return;
        var pressed = 0;
        fixer.Pressed += () => pressed++;
        ClipboardSnapshot.TrySetText("önceki pano");
        var hwnd = new WindowInteropHelper(window).Handle;
        Native.Tap(Native.VK_SHIFT);
        Native.SetForegroundWindow(hwnd);
        window.Activate();
        input.Focus();
        input.Text = "ich glaube, dass Ich recht habe. kommst du auch?";
        input.SelectAll();
        await Task.Delay(400);
        if (Native.GetForegroundWindow() != hwnd) { r.Note("noktalama canlı sınaması ATLANDI: pencere öne alınamadı."); return; }
        Native.Press([Native.VK_CONTROL, Native.VK_MENU], (ushort)'N');
        const string expected = "Ich glaube dass ich recht habe Kommst du auch";
        for (var i = 0; i < 40 && input.Text != expected; i++) await Task.Delay(100);
        r.Check(pressed == 1 && input.Text == expected, "noktalama: Ctrl+Alt+N seçili metni yerinde düzeltti", $"kutuda: “{input.Text}”, basış {pressed}");
        await Task.Delay(700);
        var restored = "";
        try { restored = Clipboard.GetText(); } catch { }
        r.Check(restored == "önceki pano", "noktalama: pano eski hâline döndü", $"panoda: “{restored}”");
        input.Select(input.Text.Length, 0);
        var none = await fixer.RunAsync();
        r.Check(none == "seçim yok" && input.Text == expected, "noktalama: seçim yokken metne dokunmadı", none);
        var custom = Shortcut.Parse("Ctrl+Shift+F9");
        r.Check(fixer.Apply(true, custom) is null && fixer.Active == custom && fixer.Apply(false, null) is null && fixer.Active is null,
            "noktalama: kısayol değiştirildi (Ctrl+Shift+F9) ve kapatıldı");
        input.Text = "";
    }

    sealed class FakePayda : HttpMessageHandler
    {
        public readonly List<(string Url, string Body)> Calls = [];
        /// <summary>Proje belgesi ve ortak metinler (sınama Payda'da değişiklik yapılmış gibi değiştirir).</summary>
        public string? ProjectBody, ContentBody;
        /// <summary>Canlıdaki eski Payda: kullanıcı adını tanımaz.</summary>
        public bool OldServer;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var url = request.RequestUri!.ToString();
            Calls.Add((url, body));
            var text = url.EndsWith("/logTouch") && body.Contains(TelegramSupport.Probe[1..])
                    ? OldServer ? """{"error":{"message":"Geçerli numara girin."}}""" : """{"error":{"message":"Hangi hesap? zorunlu."}}"""
                : url.EndsWith("/blockCustomer") || url.EndsWith("/logTouch") ? """{"result":{"ok":true}}"""
                : ProjectBody is not null && url.EndsWith("/projects/pid") ? ProjectBody
                : ContentBody is not null && url.EndsWith("/shared/content") ? ContentBody
                : url.Contains("/customers/") ? """{"fields":{"blocked":{"booleanValue":true},"fraud":{"booleanValue":true}}}"""
                : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    static async Task ServiceTest(Report r)
    {
        var fake = new FakePayda();
        var store = new MemorySessionStore();
        store.Save("payda-live", JsonSerializer.Serialize(new PaydaClient.Session("uid", "sinama@ornek.test", "T", "R", DateTimeOffset.Now.AddHours(1))));
        var settings = new AppSettings { ProjectId = "pid" };
        var service = new PaydaService(settings, Application.Current.Dispatcher, store, persists: false, handler: fake);
        service.LoadPreview(PreviewConfig, PreviewChat(), null);
        var form = new FormContent(service, () => { });
        var ok = await form.SubmitForTestAsync();
        var touch = fake.Calls.FirstOrDefault(c => c.Url.EndsWith("/logTouch"));
        using (var doc = JsonDocument.Parse(touch.Body ?? "{}"))
        {
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : default;
            string Get(string name) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) ? v.ToString() : "?";
            r.Check(ok && Get("want") == "Belirtmedi" && Get("bankSeen") == "False" && Get("outcome") == "refused" && Get("fiyatListesi") == "Göstermedim" && Get("acc") == "Mia",
                "hiçbir şey seçmeden görüşme: Belirtmedi · Görmedi · Almadı · Göstermedim · hesap Mia", touch.Body ?? "istek yok");
        }
        // Cam istiyor = hiçbir şey gösterilmedi: sohbet "akbank" ve fiyat listesi önerse bile banka Görmedi, liste Göstermedim.
        service.RecordTypedForPreview("zahlung bitte auf akbank", "Fiyat listesi 2026", "Sexchat 30min 55.-");
        // Payda aynası: formdaki seçenekler yalnız Payda'nın türleri (uydurma "Cam istiyor / Tek kullanımlık" yok).
        r.Check(service.TouchOptions.Select(o => o.Label).SequenceEqual(PreviewConfig.SaleCategories)
                && service.SaleOptions.SequenceEqual(PreviewConfig.SaleCategories),
            "form seçenekleri Payda'nın aynası: Aldı ve Almadı listeleri Payda türleri", string.Join(", ", service.TouchOptions.Select(o => o.Label)));
        var camForm = new FormContent(service, () => { });
        camForm.SelectQuick("goruntulu");   // Payda'da kamera türü yok → Payda'daki "Cam istiyor" düğmesinin kaydı
        var camOk = await camForm.SubmitForTestAsync();
        var cam = fake.Calls.LastOrDefault(c => c.Url.EndsWith("/logTouch"));
        using (var doc = JsonDocument.Parse(cam.Body ?? "{}"))
        {
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : default;
            string Get(string name) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) ? v.ToString() : "?";
            r.Check(camOk && fake.Calls.Count(c => c.Url.EndsWith("/logTouch")) == 2 && Get("wantKod") == "goruntulu" && Get("bankSeen") == "False"
                    && Get("want") == "cam istiyor · dümdüz konuşuldu"
                    && Get("fiyatListesi") == "Göstermedim" && Get("outcome") == "refused",
                "Cam istiyor: banka Görmedi · liste Göstermedim · Almadı (sohbet önerisi ezildi)", cam.Body ?? "istek yok");
        }
        // Karttaki tek dokunuş "Cam istiyor": formsuz, hesap sohbetten.
        var before = fake.Calls.Count(c => c.Url.EndsWith("/logTouch"));
        var quick = await service.QuickCamAsync();
        var q = fake.Calls.LastOrDefault(c => c.Url.EndsWith("/logTouch"));
        using (var doc = JsonDocument.Parse(q.Body ?? "{}"))
        {
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : default;
            string Get(string name) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) ? v.ToString() : "?";
            r.Check(quick && fake.Calls.Count(c => c.Url.EndsWith("/logTouch")) == before + 1 && Get("wantKod") == "goruntulu" && Get("want") == "cam istiyor · dümdüz konuşuldu"
                    && Get("bankSeen") == "False" && Get("fiyatListesi") == "Göstermedim" && Get("outcome") == "refused" && Get("acc") == "Mia",
                "kartta tek dokunuş Cam istiyor: Görmedi · Göstermedim · Almadı · hesap Mia", q.Body ?? "istek yok");
        }
        // Karttaki tek dokunuş "Buluşma istiyor": iç ayarları Cam istiyor ile aynı (sahip).
        var meetBefore = fake.Calls.Count(c => c.Url.EndsWith("/logTouch"));
        var meet = await service.QuickMeetAsync();
        var m = fake.Calls.LastOrDefault(c => c.Url.EndsWith("/logTouch"));
        using (var doc = JsonDocument.Parse(m.Body ?? "{}"))
        {
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d : default;
            string Get(string name) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var v) ? v.ToString() : "?";
            r.Check(meet && fake.Calls.Count(c => c.Url.EndsWith("/logTouch")) == meetBefore + 1 && Get("wantKod") == "bulusma" && Get("want") == "buluşma istiyor"
                    && Get("bankSeen") == "False" && Get("fiyatListesi") == "Göstermedim" && Get("outcome") == "refused" && Get("acc") == "Mia",
                "kartta tek dokunuş Buluşma istiyor: Görmedi · Göstermedim · Almadı · hesap Mia", m.Body ?? "istek yok");
        }
        foreach (var (label, code) in new[] { ("Video", "video"), ("Sexchat", "sohbet") })
        {
            var touchCount = fake.Calls.Count(c => c.Url.EndsWith("/logTouch"));
            var refusalForm = new FormContent(service, () => { });
            refusalForm.SelectWant(label);
            var saved = await refusalForm.SubmitForTestAsync();
            var calls = fake.Calls.Where(c => c.Url.EndsWith("/logTouch")).ToList();
            using var doc = JsonDocument.Parse(calls.Last().Body ?? "{}");
            var data = doc.RootElement.GetProperty("data");
            r.Check(saved && calls.Count == touchCount + 1 && data.GetProperty("want").GetString() == label
                    && data.GetProperty("wantKod").GetString() == code && data.GetProperty("outcome").GetString() == "refused",
                $"{label}: formdan Almadı kaydı doğru talep koduyla gönderildi");
        }
        var staleForm = new FormContent(service, () => { });
        var savedProject = settings.ProjectId;
        var beforeSwitch = fake.Calls.Count(c => c.Url.EndsWith("/logTouch") || c.Url.EndsWith("/addTxn"));
        settings.ProjectId = "another-project";
        var staleSaved = await staleForm.SubmitForTestAsync();
        settings.ProjectId = savedProject;
        r.Check(!staleSaved && fake.Calls.Count(c => c.Url.EndsWith("/logTouch") || c.Url.EndsWith("/addTxn")) == beforeSwitch,
            "açık kayıt formu sonradan seçilen projeye gönderilmez");
        // Ses: Türkçe duygu etiketi Payda'ya İngilizce gider.
        await service.GenerateVoiceAsync("[heyecanlı] Hallo [güler]", "Sarah", "Mia");
        var voice = fake.Calls.LastOrDefault(c => c.Url.EndsWith("/sesUret"));
        string? sentText = null;
        if (voice.Body is not null)
            using (var doc = JsonDocument.Parse(voice.Body))
                sentText = doc.RootElement.GetProperty("data").GetProperty("metin").GetString();
        r.Check(sentText == "[excited] Hallo [laughing]", "ses: duygu etiketleri İngilizceye çevrilip gönderildi", sentText ?? "istek yok");
        var marked = await service.SetBlockAsync("+41790000006", true, true, "sahte dekont");
        var block = fake.Calls.FirstOrDefault(c => c.Url.EndsWith("/blockCustomer"));
        string? sentNote = null;
        if (block.Body is not null)
            using (var doc = JsonDocument.Parse(block.Body))
                sentNote = doc.RootElement.GetProperty("data").GetProperty("note").GetString();
        r.Check(marked && block.Body?.Contains("\"fraud\":true") == true && block.Body.Contains("\"op\":\"block\"") && sentNote == "DOLANDIRICI · sahte dekont",
            "Dolandırıcı: blockCustomer fraud:true + not “DOLANDIRICI · …” (eski Payda da tanır)", block.Body ?? "istek yok");
        r.Check(fake.Calls.All(c => c.Url.StartsWith("https://europe-west1-payda-platform.cloudfunctions.net/") || c.Url.StartsWith("https://firestore.googleapis.com/")),
            "istekler yalnız Payda uçlarına (sahte sunucuda yakalandı, ağa çıkmadı)");
    }

    /// <summary>Sahte GitHub: son sürüm yanıtı + paket. Ağa çıkılmaz.</summary>
    sealed class FakeGitHub(byte[] package, string digest, string version = "99.0.0", bool online = true, bool includesPackage = true) : HttpMessageHandler
    {
        public readonly List<string> Urls = [];
        public bool Online { get; set; } = online;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Urls.Add(url);
            if (url == ReleaseUpdate.LatestUrl.ToString())
            {
                if (!Online) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var json = System.Text.Json.JsonSerializer.Serialize(new
                {
                    tag_name = $"v{version}",
                    assets = new[]
                    {
                        new { name = $"Gozcu-Kurulum-{version}.exe",
                            browser_download_url = $"https://github.com/RelaxS1/gozcu-app/releases/download/v{version}/Gozcu-Kurulum-{version}.exe",
                            digest = $"sha256:{digest}" },
                    }.Take(includesPackage ? 1 : 0),
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });
        }
    }

    static async Task UpdaterTest(Report r, string dir)
    {
        var package = Encoding.UTF8.GetBytes("sahte kurulum paketi " + Guid.NewGuid());
        var good = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(package)).ToLowerInvariant();
        var updater = new Updater(new FakeGitHub(package, good));
        var result = await updater.CheckAsync();
        r.Check(updater.Available is { Version: "99.0.0" } && result.Contains("99.0.0"), $"güncelleme: yeni sürüm görüldü ({Updater.CurrentVersion} → 99.0.0)", result);
        var folder = Path.Combine(dir, "guncelleme");
        var path = await updater.DownloadAsync(updater.Available!, folder);
        r.Check(File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(package), "güncelleme: paket indirildi, SHA-256 tuttu", path);
        var bad = new Updater(new FakeGitHub(package, new string('0', 64)));
        await bad.CheckAsync();
        var rejected = false;
        try { await bad.DownloadAsync(bad.Available!, Path.Combine(dir, "guncelleme-bozuk")); }
        catch (InvalidDataException) { rejected = true; }
        r.Check(rejected && !File.Exists(Path.Combine(dir, "guncelleme-bozuk", "Gozcu-Kurulum-99.0.0.exe")), "güncelleme: SHA-256 tutmayan paket silindi, kurulmadı");
        r.Check(Updater.InstallerArguments.Contains("/VERYSILENT") && Updater.InstallerArguments.Contains("/RELAUNCH=1"), "güncelleme: sessiz kurulum + yeniden açma bağımsız değişkenleri");
        // Paket önceden indiyse yeniden indirilmez.
        var again = new FakeGitHub(package, good);
        var cached = new Updater(again);
        await cached.CheckAsync();
        await cached.DownloadAsync(cached.Available!, folder);
        r.Check(again.Urls.Count == 1, "güncelleme: önceden inen paket yeniden indirilmedi", $"{again.Urls.Count} istek");
        // Kurulum başarısız olursa Gözcü kapalı kalmaz: eldeki sürüm yeniden açılır (gerçek cmd ile, sahte kurulum ve sahte uygulama).
        var relaunch = Path.Combine(dir, "yeniden acildi.cmd");
        var marker = Path.Combine(dir, "yeniden-acildi.txt");
        File.WriteAllText(relaunch, $"@echo %1> \"{marker}\"\r\n@exit\r\n");
        using (System.Diagnostics.Process.Start(Updater.InstallCommand(Path.Combine(Environment.SystemDirectory, "where.exe"), relaunch))) { }
        for (var i = 0; i < 50 && !File.Exists(marker); i++) await Task.Delay(100);
        await Task.Delay(100);
        r.Check(File.Exists(marker) && File.ReadAllText(marker).Contains("--tray"), "güncelleme: kurulum başarısız olunca eldeki sürüm yeniden açıldı");
        await StartupGateTest(r, dir, package, good);
        Directory.Delete(folder, true);
    }

    static readonly PaydaProjectConfig PreviewConfig = new("onizleme", "Gözcü Demo", ["Lara", "Mia"], ["Ziraat", "Akbank"],
        ["Sexchat", "Fotoğraf", "Video", "Dominachat", "Bahşiş"], ["Samimi", "Resmi", "Arkadaşça"], ["Fiyat listesi 2026"]);

    static ChatIdentity PreviewChat() => new("Ferdium", "Ferdium", "Ferdium - Mia - WhatsApp", IntPtr.Zero, "+41791234567", null);

    static PaydaCustomer PreviewCustomer(bool fraud)
    {
        var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
        const long day = 86_400_000;
        var fields = new Dictionary<string, object?>
        {
            ["count"] = 3L, ["totalTry"] = 9042.0,
            ["purchases"] = new List<object?>
            {
                new Dictionary<string, object?> { ["atMs"] = now - 2 * day, ["cat"] = "Video", ["acc"] = "Mia", ["bank"] = "Akbank", ["amount"] = 70L, ["cur"] = "CHF" },
                new Dictionary<string, object?> { ["atMs"] = now - 9 * day, ["cat"] = "Sexchat", ["acc"] = "Lara", ["bank"] = "Ziraat", ["amount"] = 55L, ["cur"] = "CHF" },
                new Dictionary<string, object?> { ["atMs"] = now - 20 * day, ["cat"] = "Fotoğraf", ["acc"] = "Mia", ["bank"] = "Akbank", ["amount"] = 25L, ["cur"] = "CHF" },
            },
            ["touches"] = new List<object?>
            {
                new Dictionary<string, object?> { ["atMs"] = now - day, ["acc"] = "Lara", ["want"] = "Cam istiyor", ["outcome"] = "refused", ["bankSeen"] = true, ["bank"] = "Ziraat" },
                new Dictionary<string, object?> { ["atMs"] = now - 5 * day, ["acc"] = "Mia", ["want"] = "Belirtmedi", ["outcome"] = "nofollow", ["bankSeen"] = false, ["bank"] = "" },
            },
        };
        if (fraud)
        {
            // Eski Payda biçimi: "fraud" alanı yok, yalnız engel + işaretli not → kart yine kırmızı DOLANDIRICI.
            fields["blocked"] = true;
            fields["blockNote"] = "DOLANDIRICI · Sahte dekont gönderdi";
            fields["blockedByName"] = "Ece";
        }
        return new PaydaCustomer("41791234567", fields);
    }

    static PaydaService PreviewService(bool fraud, string typed = "hallo schatz, zahlung bitte auf akbank")
    {
        var store = new MemorySessionStore();
        store.Save("payda-live", JsonSerializer.Serialize(new PaydaClient.Session("uid", "ekip@ornek.test", "T", "R", DateTimeOffset.Now.AddHours(1))));
        var service = new PaydaService(new AppSettings { ProjectId = "onizleme" }, Application.Current.Dispatcher, store, persists: false);
        service.LoadPreview(PreviewConfig, PreviewChat(), PreviewCustomer(fraud));
        service.RecordTypedForPreview(typed, "Fiyat listesi 2026", "Sexchat 30min 55.-\n12 videos und 25 bilder 70.-\nDickrating 25.-");
        return service;
    }

    static async Task Previews(Report r, string dir, Window chatWindow)
    {
        var shots = new List<string>();
        async Task Shot(string name, Window window)
        {
            window.Show();
            await Task.Delay(350);
            window.UpdateLayout();
            if (window.Content is FrameworkElement content)
            {
                SavePng(content, Path.Combine(dir, name + ".png"));
                shots.Add(name);
            }
        }

        var normal = PreviewService(false);
        var card = new CardWindow(normal) { PreviewMode = true, Left = 1040, Top = 40 };
        await Shot("kart", card);
        var rogue = PreviewService(true, "");
        var rogueCard = new CardWindow(rogue) { PreviewMode = true, Left = 1040, Top = 40 };
        await Shot("kart-dolandirici", rogueCard);
        var voiceService = PreviewService(false);
        var voiceCard = new CardWindow(voiceService) { PreviewMode = true, Left = 1040, Top = 40 };
        voiceCard.ToggleVoice(tagsOpen: true, initialText: "[heyecanlı] Hallo Schatz, bin gleich da ");
        await Shot("kart-ses", voiceCard);
        voiceCard.Close();
        var updateCard = new CardWindow(PreviewService(false)) { PreviewMode = true, Left = 1040, Top = 40, UpdateAvailable = () => ("9.9.9", false) };
        updateCard.Render();
        await Shot("kart-guncelleme", updateCard);
        updateCard.Close();
        var confirmCard = new CardWindow(PreviewService(false, "")) { PreviewMode = true, Left = 1040, Top = 40 };
        confirmCard.ShowFraudConfirm();
        await Shot("kart-dolandirici-onay", confirmCard);
        confirmCard.Close();

        // Masaüstü görüntüsü: sahte sohbet + yanında kart (gerçek Windows çizimi, Fluent tema)
        rogueCard.Hide();
        card.Left = chatWindow.Left + chatWindow.Width + 8;
        card.Top = chatWindow.Top;
        card.Show();
        await Task.Delay(500);
        try
        {
            var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
            using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
            bitmap.Save(Path.Combine(dir, "masaustu.png"), System.Drawing.Imaging.ImageFormat.Png);
            shots.Add("masaustu");
        }
        catch (Exception e) { r.Note("masaüstü görüntüsü alınamadı: " + e.Message); }
        card.Close();
        rogueCard.Close();

        var form = PreviewService(false, "ok 70.- auf akbank bitte");
        await Shot("form-gorusme", Ui.Dialog("Payda — kayıt", new FormContent(form, () => { }), 760));
        await Shot("form-satis", Ui.Dialog("Payda — kayıt", new FormContent(form, () => { }, "70"), 760));
        await Shot("dolandirici", Ui.Dialog("Payda", BlockContent.Build(form, BlockMode.Fraud, () => { }), 480));
        await Shot("hatirlatma", Ui.Dialog("Hatırlatma", ReminderContent.Build(form, () => { }), 480));
        await Shot("ses", Ui.Dialog("Sesli mesaj", VoiceContent.Build(form, () => { }, "Hallo Schatz, ich bin gleich wieder da"), 520));
        var replies = new RepliesStore(Path.Combine(dir, "veri", "yanitlar-onizleme.json"), persists: false);
        await Shot("aktar", Ui.Dialog("Hazır Yanıtlar’a ekle", new ImportContent(form, replies, () => { }), 680));

        var host = new PreviewHost();
        host.SeenWindows["ferdium|Mia"] = "Ferdium · Mia";
        host.SeenWindows["whatsapp.root|"] = "WhatsApp";
        var main = new MainWindow(form, replies, host);
        main.RenderPayda();
        foreach (var (page, file) in new[] { ("Başlangıç", "ana-baslangic"), ("Payda", "ana-payda"), ("Hazır Yanıtlar", "ana-yanitlar"), ("Noktalama düzeltici", "ana-noktalama"), ("Genel", "ana-genel"), ("İzinler", "ana-izinler") })
        {
            main.ShowPage(page);
            await Shot(file, main);
        }
        // İzinler: Windows'ta erişilebilirlik izni istenmez; liste en az bildirim / açılış / yetki maddelerini içerir.
        var needs = Requirements.All(fresh: true);
        r.Check(needs.Count >= 3 && needs.Any(n => n.Key == "bildirim") && needs.Any(n => n.Key == "yetki"), "İzinler: gerekenler denetlendi",
            string.Join(" · ", needs.Select(n => $"{n.Title}: {(n.Ok ? "tamam" : "eksik")}")));
        main.Hide();
        foreach (Window w in Application.Current.Windows) if (w != chatWindow && w != main) w.Hide();
        r.Check(shots.Count >= 10, "ekran görüntüleri yazıldı", string.Join(", ", shots));
    }

    public static void SavePng(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(element);
        var width = Math.Max(1, element.ActualWidth);
        var height = Math.Max(1, element.ActualHeight);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Ui.Surface, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, width, height));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
