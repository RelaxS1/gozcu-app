using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EkranCeviri.Cekirdek;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Ekran Çeviri (artık Gözcü'nün içinde):
/// a) kısayollar: Noktalama düzeltici ile aynı birleşim iki yönde de reddedilir (sayfadaki uyarı metniyle), gerçek
///    Ctrl+Alt+C basışı Gözcü'ye ulaşır;
/// b) GERÇEK OCR uçtan uca: sahte sohbet penceresindeki Almanca balonlar Windows yazı tanımayla okunur, ücretsiz motorla
///    çevrilir ve çeviri katmanı bölgenin üstüne oturur (ağ yoksa hafıza tohumlanıp aynı yol yeniden yürür); katman
///    ekran görüntüsüne girmediği için (WDA_EXCLUDEFROMCAPTURE) bileşik PNG çizilir;
/// c) geçiş: eski Gözcü klasöründe çalışan GERÇEK ayrı EkranCeviri.exe (GitHub son sürüm, "--sinama") kapatılır, ayarları
///    ve DPAPI anahtarı taşınır, dosyası silinir, bildirim bir kez çıkar;
/// d) sayfanın ekran görüntüleri.
/// </summary>
public static partial class SelfTest
{
    static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in LogicalDescendants(child)) yield return deeper;
        }
    }

    /// <summary>Soldaki araç listesinde başlığı taşıyan satırın sırası (sayfa sırası değişse de doğru sekme seçilir).</summary>
    static int ToolIndex(Window main, string title)
    {
        foreach (var button in LogicalDescendants(main).OfType<Button>())
            if (button.Parent is StackPanel list && LogicalDescendants(button).OfType<TextBlock>().Any(t => t.Text == title))
                return list.Children.IndexOf(button);
        return -1;
    }

    static async Task<bool> WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > timeout) return false;
            await Task.Delay(100);
        }
        return true;
    }

    static async Task EkranCeviriTest(Report r, string dir)
    {
        var notices = new List<string>();
        // Gözcü açılışına eklenen iş: servis + ayar okuma (+ kısayol kaydı); çeviri motoru ilk kullanımda kurulur.
        var openWatch = Stopwatch.StartNew();
        var service = new EkranCeviriServisi((title, _) => notices.Add(title));
        _ = service.Settings;
        var openCost = openWatch.Elapsed;
        EkranCeviriServisi.Shared = service;
        Window? chat = null;
        MainWindow? main = null;
        try
        {
            _ = service.Engine;
            r.Check(service.Loaded && Directory.Exists(service.Folder) && service.Folder.StartsWith(AppPaths.Root, StringComparison.OrdinalIgnoreCase),
                "Ekran Çeviri: Gözcü'nün içinde kuruldu (ayrı program yok), dosyaları Gözcü'nün veri klasöründe",
                $"{service.StartupTime?.TotalMilliseconds:0} ms ilk kurulum · {service.Folder}");
            r.Note($"Ekran Çeviri ölçümü: Gözcü açılışına eklenen {openCost.TotalMilliseconds:0} ms (kütüphane yükleme + ayar okuma); " +
                   $"çeviri motoru ilk kullanımda {service.StartupTime?.TotalMilliseconds:0} ms");
            service.Change(a => { a.Motor = "hizli"; a.HedefDil = "tr"; a.DilModu = "alman"; a.CanliAcik = false; a.KisayolAcik = true; });

            await HotkeyConflictTest(r, service);
            chat = await OcrOverlayTest(r, service, dir);
            chat?.Close();
            chat = null;
            await MigrationTest(r, service, dir);

            // d) Sayfa: ana pencerede soldaki listeden seçilerek; görünen kısım + sayfanın tamamı.
            var replies = new RepliesStore(Path.Combine(dir, "veri", "yanitlar-ekran-ceviri.json"), persists: false);
            main = new MainWindow(PreviewService(false), replies, new PreviewHost());
            var index = ToolIndex(main, "Ekran Çeviri");
            r.Check(index >= 0, "Ekran Çeviri soldaki araç listesinde", $"sıra {index}");
            if (index >= 0)
            {
                main.ShowTab(index);
                main.Show();
                await Task.Delay(600);
                main.UpdateLayout();
                SavePng((FrameworkElement)main.Content, Path.Combine(dir, "ana-ekran-ceviri.png"));
                var page = LogicalDescendants(main).OfType<EkranCeviriPage>().FirstOrDefault();
                if (page is not null) SavePng(page, Path.Combine(dir, "ekran-ceviri-sayfa-tam.png"));
                List<string> texts = page is null ? new() : LogicalDescendants(page).OfType<TextBlock>().Select(t => t.Text).ToList();
                r.Check(page is not null && page.Engine is not null && texts.Contains("Bölge seç ve çevir") && texts.Contains("Yazdığımı çevir")
                        && texts.Any(t => t.StartsWith("Çalışıyor:", StringComparison.Ordinal)) && texts.Contains("Gözcü’nün kısayolları"),
                    "Ekran Çeviri sayfası: durum, iki eylem kartı, kısayol durumu ve Gözcü kısayol listesi görünüyor",
                    string.Join(" · ", texts.Where(t => t.StartsWith("Çalışıyor", StringComparison.Ordinal) || t.StartsWith("• ", StringComparison.Ordinal))));
                r.Note("ekran görüntüleri: ana-ekran-ceviri, ekran-ceviri-sayfa-tam, ekran-ceviri-katman");
            }
        }
        catch (Exception e) { r.Check(false, "Ekran Çeviri sınaması beklenmedik biçimde durdu", e.ToString()); }
        finally
        {
            chat?.Close();
            main?.Hide();
            try { service.CloseOverlay(); } catch { }
            service.Dispose();
            // Sonraki ekran görüntüleri (önizlemeler) için boş, kurulmamış bir servis.
            EkranCeviriServisi.Shared = new EkranCeviriServisi(null);
            Hotkeys.Release(Hotkeys.Sentence);
        }
    }

    /// <summary>a) Noktalama düzeltici ↔ Ekran Çeviri: aynı birleşim iki yönde de reddedilir; gerçek basış Gözcü'ye ulaşır.</summary>
    static async Task HotkeyConflictTest(Report r, EkranCeviriServisi service)
    {
        using var fixer = new SentenceFixer();
        var page = new EkranCeviriPage(service);
        try
        {
            var sentence = Shortcut.Parse("Ctrl+Shift+F9")!;
            var sentenceProblem = Hotkeys.ApplySentence(fixer, true, sentence);
            var pageProblem = page.SaveHotkey(sentence);
            r.Check(sentenceProblem is null && pageProblem is not null && pageProblem.Contains(Hotkeys.Sentence) && service.ActiveHotkey != (sentence.Modifiers, (uint)sentence.Key),
                "Kısayol çakışması: Noktalama düzelticinin birleşimi Ekran Çeviri'ye verilemedi, sayfada uyarı çıktı",
                pageProblem ?? sentenceProblem ?? "");

            var translateProblem = page.SaveHotkey(EkranCeviriPage.DefaultHotkey);
            var reverse = Hotkeys.ApplySentence(fixer, true, Shortcut.Parse("Ctrl+Alt+C"));
            r.Check(translateProblem is null && service.ActiveHotkey == (3u, 0x43u) && reverse is not null && reverse.Contains(Hotkeys.Translate) && fixer.Active is null,
                "Kısayol çakışması: Ekran Çeviri'nin Ctrl+Alt+C'si Noktalama düzelticiye verilemedi",
                reverse ?? translateProblem ?? "");

            var again = Hotkeys.ApplySentence(fixer, true, sentence);
            var owners = Hotkeys.All();
            r.Check(again is null && owners.Count == 2 && owners.Any(o => o.Owner == Hotkeys.Sentence) && owners.Any(o => o.Owner == Hotkeys.Translate),
                "Gözcü kısayol listesi iki aracı ayrı birleşimlerle tutuyor",
                string.Join(", ", owners.Select(o => $"{o.Owner}={o.Mods}/{o.Key:X}")));

            var pressed = 0;
            service.HotkeyCountsOnly = true;
            service.HotkeyPressed += () => pressed++;
            await Task.Delay(200);
            Native.Press([Native.VK_CONTROL, Native.VK_MENU], (ushort)'C');
            await WaitFor(() => pressed > 0, TimeSpan.FromSeconds(3));
            r.Check(pressed == 1, "Ekran Çeviri: gerçek Ctrl+Alt+C basışı Gözcü'nün genel kısayoluna ulaştı", $"{pressed} kez");
        }
        finally
        {
            service.HotkeyCountsOnly = false;
            Hotkeys.ApplySentence(fixer, false, null);
        }
    }

    /// <summary>b) Gerçek OCR → bloklar → çeviri → katman. Dönen pencere çağıranda kapatılır.</summary>
    static async Task<Window?> OcrOverlayTest(Report r, EkranCeviriServisi service, string dir)
    {
        static Border Bubble(string text, bool mine)
        {
            var bubble = new Border
            {
                Background = new SolidColorBrush(mine ? Color.FromRgb(0xD9, 0xFD, 0xD3) : Color.FromRgb(0xEC, 0xEC, 0xEE)),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 14, 10), Margin = new Thickness(0, 0, 0, 14),
                HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left, MaxWidth = 380,
                Child = new TextBlock { Text = text, FontSize = 20, FontFamily = new FontFamily("Segoe UI"), Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap },
            };
            return bubble;
        }
        var conversation = new StackPanel { Margin = new Thickness(20) };
        conversation.Children.Add(Bubble("Hallo, wie geht es dir heute?", false));
        conversation.Children.Add(Bubble("Ich komme morgen um acht Uhr.", false));
        conversation.Children.Add(Bubble("Tamam, yarın görüşürüz", true));
        conversation.Children.Add(Bubble("Kannst du mich danach anrufen?", false));
        var surface = new Border { Background = Brushes.White, Child = conversation };
        var chat = new Window
        {
            Title = "Sahte sohbet", Width = 720, Height = 400, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Topmost = true, Background = Brushes.White, Content = surface, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowActivated = true,
        };
        chat.Show();
        chat.Activate();
        await Task.Delay(500);
        var origin = surface.PointToScreen(new Point(0, 0));
        var dpi = VisualTreeHelper.GetDpi(surface);
        var region = new Rect(origin.X, origin.Y, surface.ActualWidth * dpi.DpiScaleX, surface.ActualHeight * dpi.DpiScaleY);
        var engine = service.Engine;

        async Task<(List<Blok> Blocks, TimeSpan Took)> Translate()
        {
            var watch = Stopwatch.StartNew();
            if (!engine.BolgeCevir(region)) return (new List<Blok>(), watch.Elapsed);
            await Task.Delay(300);
            await WaitFor(() => !engine.IsSuruyor && engine.KatmanAcik, TimeSpan.FromSeconds(35));
            await WaitFor(() => !engine.IsSuruyor, TimeSpan.FromSeconds(5));
            return (engine.MevcutBloklarKopya(), watch.Elapsed);
        }

        var (blocks, took) = await Translate();
        // Bloklayıcı: sola yaslı = karşı taraf, sağa yaslı = ben (Benim). İkisi de çevrilir (Mac davranışı); Türkçe
        // yazdığım mesaj motora gitmez, olduğu gibi kalır.
        var targets = blocks.Where(b => b.Hedef && !b.Benim).ToList();
        var read = string.Join(" | ", blocks.Select(b => (b.Benim ? "ben: " : "karşı: ") + b.Metin));
        r.Check(engine.KatmanAcik && targets.Count >= 2 && targets.Any(b => b.Metin.Contains("Hallo", StringComparison.OrdinalIgnoreCase))
                && targets.Any(b => b.Metin.Contains("morgen", StringComparison.OrdinalIgnoreCase))
                && blocks.Any(b => b.Benim && b.Metin.StartsWith("Tamam", StringComparison.OrdinalIgnoreCase)),
            "Ekran Çeviri: gerçek yazı tanıma sahte sohbetteki Almanca balonları okudu, karşı tarafı ayırdı, katman açıldı",
            $"{took.TotalSeconds:0.0} sn · {read}");

        var source = "ücretsiz motor (ağ)";
        if (targets.Count > 0 && targets.All(b => string.IsNullOrWhiteSpace(b.Ceviri)))
        {
            // Ağ yok ya da ücretsiz motor yanıt vermedi: aynı yolu hafızadan yürüt (OCR → blok → hafıza → katman).
            r.Note("ücretsiz motor yanıt vermedi: " + string.Join(", ", notices(service)));
            var i = 0;
            foreach (var b in targets) engine.Hafiza.Ata(b.Anahtar, $"Sınama çevirisi {++i}: merhaba, nasılsın", b.Metin);
            service.CloseOverlay();
            (blocks, took) = await Translate();
            targets = blocks.Where(b => b.Hedef && !b.Benim).ToList();
            source = "hafıza (ağ yok)";
        }
        var translated = targets.Where(b => !string.IsNullOrWhiteSpace(b.Ceviri)).ToList();
        r.Check(engine.KatmanAcik && translated.Count >= 2,
            "Ekran Çeviri: Almanca balonlar Türkçeye çevrildi ve katmana yazıldı",
            $"{source} · " + string.Join(" | ", translated.Select(b => $"{b.Metin} → {b.Ceviri}")));

        if (engine.Katman is { Content: FrameworkElement layer })
        {
            var at = layer.PointToScreen(new Point(0, 0));
            r.Check(Math.Abs(at.X - region.X) <= 3 && Math.Abs(at.Y - region.Y) <= 3,
                "Ekran Çeviri: katman seçilen bölgenin tam üstünde",
                $"bölge {region.X:0},{region.Y:0} · katman {at.X:0},{at.Y:0}");
            await Task.Delay(400);
            SaveComposite(surface, [layer, engine.Cubuk?.Content as FrameworkElement], Path.Combine(dir, "ekran-ceviri-katman.png"));
        }
        else r.Check(false, "Ekran Çeviri: katman penceresi yok");

        service.CloseOverlay();
        await Task.Delay(200);
        r.Check(!engine.KatmanAcik, "Ekran Çeviri: “Ekrandaki çeviriyi kapat” katmanı kapattı");
        return chat;

        static IEnumerable<string> notices(EkranCeviriServisi s) => s.LastNotice is { } n ? [n.Title, n.Body] : [];
    }

    /// <summary>Katman ve çubuk ekran görüntüsüne girmez (WDA_EXCLUDEFROMCAPTURE): sohbet + katman + çubuk ekrandaki
    /// yerlerine göre tek resimde çizilir.</summary>
    static void SaveComposite(FrameworkElement baseElement, FrameworkElement?[] layers, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(baseElement);
        var origin = baseElement.PointToScreen(new Point(0, 0));
        var parts = new List<(FrameworkElement Element, Rect Bounds)> { (baseElement, new Rect(0, 0, baseElement.ActualWidth, baseElement.ActualHeight)) };
        foreach (var layer in layers)
        {
            if (layer is null || layer.ActualWidth < 1) continue;
            var at = layer.PointToScreen(new Point(0, 0));
            parts.Add((layer, new Rect((at.X - origin.X) / dpi.DpiScaleX, (at.Y - origin.Y) / dpi.DpiScaleY, layer.ActualWidth, layer.ActualHeight)));
        }
        var bounds = parts[0].Bounds;
        foreach (var part in parts) bounds.Union(part.Bounds);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.DimGray, null, new Rect(0, 0, bounds.Width, bounds.Height));
            foreach (var (element, rect) in parts)
                // Görünüm kutusu öğenin kendi alanı: yoksa VisualBrush yalnız çizili kısmı (yamaları) alana gerer ve yamalar
                // balonlardan kaymış görünür.
                dc.DrawRectangle(new VisualBrush(element)
                {
                    ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, element.ActualWidth, element.ActualHeight),
                    Stretch = Stretch.Fill,
                }, null, new Rect(rect.X - bounds.X, rect.Y - bounds.Y, rect.Width, rect.Height));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * dpi.DpiScaleX), (int)Math.Ceiling(bounds.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>c) Ayrı programdan geçiş: gerçek EkranCeviri.exe eski Gözcü klasöründen çalışırken.</summary>
    static async Task MigrationTest(Report r, EkranCeviriServisi service, string dir)
    {
        var oldTool = EkranCeviriGecis.OldToolFolder;
        var oldData = EkranCeviriGecis.OldDataFolder;
        var root = Path.Combine(dir, "gecis");
        EkranCeviriGecis.OldToolFolder = Path.Combine(root, "Araclar", "EkranCeviri");
        EkranCeviriGecis.OldDataFolder = Path.Combine(root, "eski-veri");
        var newFolder = Path.Combine(root, "yeni-veri", "EkranCeviri");
        var exe = Path.Combine(EkranCeviriGecis.OldToolFolder, EkranCeviriGecis.ExeName);
        var testKey = "xai-sinama" + new string('k', 36);
        Process? old = null;
        try
        {
            Directory.CreateDirectory(EkranCeviriGecis.OldToolFolder);
            Directory.CreateDirectory(EkranCeviriGecis.OldDataFolder);
            // Eski programın verisi: ayar dosyası + aynı kullanıcı/aynı entropiyle DPAPI anahtar (ayrı programın kendi kodu).
            File.WriteAllText(Path.Combine(EkranCeviriGecis.OldDataFolder, "config.json"),
                "{\"HedefDil\":\"en\",\"Motor\":\"hizli\",\"Kisilik\":\"sinama-uslup\",\"KisayolTus\":67,\"KisayolMod\":3}");
            File.WriteAllText(Path.Combine(EkranCeviriGecis.OldDataFolder, "hafiza.json"), "{}");
            Konum.Ayarla(EkranCeviriGecis.OldDataFolder);
            AnahtarKasasi.Kaydet(testKey);
            Konum.Ayarla(service.Folder);
            File.WriteAllText(Path.Combine(AppPaths.Root, "ekran-ceviri.json"), "{\"StartWithGozcu\":true}");

            // Gerçek ayrı program (GitHub son sürüm); indirilemezse yerine başka bir süreç (kapatma/silme yine sınanır).
            var real = false;
            var watch = Stopwatch.StartNew();
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Gozcu-Sinama");
                var bytes = await http.GetByteArrayAsync("https://github.com/RelaxS1/EkranCeviri/releases/latest/download/EkranCeviri.exe");
                await File.WriteAllBytesAsync(exe, bytes);
                real = bytes.Length > 1_000_000;
            }
            catch (Exception e) { r.Note("ayrı EkranCeviri.exe indirilemedi (" + e.GetType().Name + "); yerine ping.exe kopyası"); }
            if (!real) File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, overwrite: true);
            service.SuspendHotkey();   // gerçek program Ctrl+Alt+C'yi alabilsin (kullanıcıdaki durum)
            old = Process.Start(new ProcessStartInfo(exe, real ? "--sinama" : "-n 300 127.0.0.1")
                { UseShellExecute = false, CreateNoWindow = !real, WorkingDirectory = EkranCeviriGecis.OldToolFolder });
            var pid = (uint)(old?.Id ?? 0);
            var started = old is not null && await WaitFor(() => !real || EkranCeviriGecis.WindowsOf(new HashSet<uint> { pid }).Count > 0, TimeSpan.FromSeconds(20));
            if (real) await Task.Delay(3000);   // açılışını bitirsin, kısayolunu kaydetsin
            var heldByOld = service.ApplyHotkey();
            r.Check(started && old is { HasExited: false } && EkranCeviriServisi.StandaloneRunning,
                $"Geçiş: eski Gözcü klasöründe ayrı Ekran Çeviri çalışıyor ({(real ? "gerçek EkranCeviri.exe" : "yedek süreç")})",
                $"{watch.Elapsed.TotalSeconds:0.0} sn · {new FileInfo(exe).Length} bayt · kısayol: {heldByOld ?? "Gözcü aldı"}");

            var result = await Task.Run(() => EkranCeviriGecis.Run(newFolder));
            var running = Process.GetProcessesByName(EkranCeviriGecis.ProcessName);
            foreach (var p in running) p.Dispose();
            r.Check(result.HadOldApp && result.Closed == 1 && old is { HasExited: true } && running.Length == 0,
                "Geçiş: çalışan ayrı Ekran Çeviri kapatıldı", result.Graceful ? "nazikçe (oturum kapanışı iletisiyle)" : "zorla (6 sn'de kapanmadı)");
            r.Check(result.Removed && !Directory.Exists(EkranCeviriGecis.OldToolFolder) && !File.Exists(Path.Combine(AppPaths.Root, "ekran-ceviri.json")),
                "Geçiş: eski EkranCeviri.exe klasörü ve eski başlatma ayarı silindi");

            Konum.Ayarla(newFolder);
            var moved = Ayarlar.Yukle();
            Konum.Ayarla(service.Folder);
            r.Check(result.Imported >= 3 && result.KeyImported && moved.HedefDil == "en" && moved.Kisilik == "sinama-uslup" && moved.GrokApiKey == testKey
                    && File.Exists(Path.Combine(EkranCeviriGecis.OldDataFolder, "config.json")),
                "Geçiş: ayarlar, hafıza ve DPAPI anahtarı yeni klasöre taşındı ve okundu (eski veri yerinde)",
                $"{result.Imported} dosya · hedef {moved.HedefDil} · anahtar {(moved.GrokApiKey == testKey ? "çözüldü" : "ÇÖZÜLEMEDİ")}");
            r.Check(result.Notice?.Title == "Ekran Çeviri artık Gözcü’nün içinde" && File.Exists(EkranCeviriGecis.MarkerPath(newFolder)),
                "Geçiş: kullanıcıya sade Türkçe bildirim hazır", result.Notice?.Body ?? "");
            var again = EkranCeviriGecis.Run(newFolder);
            r.Check(again.Notice is null && again.Imported == 0 && !again.HadOldApp, "Geçiş: ikinci açılışta tekrar bildirim/kopya yok");

            var after = service.ApplyHotkey();
            r.Check(after is null && service.ActiveHotkey == (3u, 0x43u), "Geçiş: eski program kapanınca Ctrl+Alt+C Gözcü'de", after ?? "");
        }
        catch (Exception e) { r.Check(false, "Geçiş sınaması beklenmedik biçimde durdu", e.ToString()); }
        finally
        {
            try { if (old is { HasExited: false }) old.Kill(true); } catch { }
            old?.Dispose();
            Konum.Ayarla(service.Folder);
            EkranCeviriGecis.OldToolFolder = oldTool;
            EkranCeviriGecis.OldDataFolder = oldData;
            try { Directory.Delete(root, true); } catch (Exception e) { r.Note("geçiş klasörü silinemedi: " + e.Message); }
        }
    }
}
