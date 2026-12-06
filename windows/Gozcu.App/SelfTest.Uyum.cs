using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Araçların birlikte çalışması (Hazır Yanıtlar, Noktalama, OtoTıklayıcı, Video Kırpıcı) — gerçek SendInput ve gerçek
/// kancalarla, yalnız kendi sınama penceremizde. OtoTıklayıcı ayrı bir örnekle sınanır (ayarı kanıt klasöründe).
/// </summary>
public static partial class SelfTest
{
    static async Task WaitFor(Func<bool> done, int timeoutMs)
    {
        for (var waited = 0; waited < timeoutMs && !done(); waited += 50) await Task.Delay(50);
    }

    /// <summary>Kullanıcı basmış gibi (Gözcü işareti olmadan) tuş ya da fare tuşu: basış + bırakış.</summary>
    static async Task UserPress(RepeaterInput input)
    {
        RepeaterOutput.SendRaw(input, true, mark: false);
        await Task.Delay(30);
        RepeaterOutput.SendRaw(input, false, mark: false);
    }

    /// <summary>Kısayol eşleştiricisini sıfırlar (Esc denetim karakteridir).</summary>
    static async Task ResetMatcher()
    {
        await UserPress(RepeaterInput.Key(Native.VK_ESCAPE));
        await Task.Delay(80);
    }

    static string ClipboardText()
    {
        try { return Clipboard.GetText(); } catch { return ""; }
    }

    static async Task UyumTest(Report r, string dir)
    {
        ConflictChecks(r);
        await JobTest(r);

        var window = new Window
        {
            Title = "Gözcü uyum sınaması", Width = 560, Height = 380, Left = 60, Top = 60, Topmost = true,
            Background = Brushes.White, ShowActivated = true,
        };
        var input = new TextBox { Margin = new Thickness(16), FontSize = 15, Height = 36 };
        var target = new Border { Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE7, 0xEB)), Height = 220, Margin = new Thickness(16, 0, 16, 16) };
        var column = new DockPanel();
        DockPanel.SetDock(input, Dock.Top);
        column.Children.Add(input);
        column.Children.Add(target);
        window.Content = column;
        int clicks = 0, xbuttons = 0, f9 = 0;
        target.PreviewMouseLeftButtonDown += (_, _) => clicks++;
        window.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton2) xbuttons++; };
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.F9) f9++; };

        var keyboard = new KeyboardWatcher(window.Dispatcher) { AllowOwnProcess = true };
        var zir = new ReadyReply { Label = "Ziraat IBAN", Abbreviation = "/zir", Content = "Ziraat TR00 0000 0000" };
        var doubleA = new ReadyReply { Label = "Çift a", Abbreviation = "/aa", Content = "GENİŞLEDİ" };
        keyboard.Update([zir, doubleA]);
        var matched = 0;
        keyboard.Matched += async (match, _) => { matched++; await Expander.ExpandAsync(match, keyboard); };
        Repeater? repeater = null;
        window.Show();
        try
        {
            if (!keyboard.Install()) { r.Check(false, "uyum: klavye kancası kurulamadı"); return; }
            var hwnd = new WindowInteropHelper(window).Handle;
            Native.Tap(Native.VK_SHIFT);
            Native.SetForegroundWindow(hwnd);
            window.Activate();
            input.Focus();
            await Task.Delay(400);
            if (Native.GetForegroundWindow() != hwnd)
            {
                r.Note("uyum canlı sınamaları ATLANDI: sınama penceresi öne alınamadı (etkileşimli masaüstü yok).");
                return;
            }
            ClipboardSnapshot.TrySetText("önceki pano");

            // 1) Kanca kendi iş parçacığında: arayüz meşgulken de tuşlar anında görülür, hiçbiri kaybolmaz.
            var uiThread = Environment.CurrentManagedThreadId;
            r.Check(InputHooks.Shared.ThreadManagedId is { } hookThread && hookThread != uiThread,
                "giriş katmanı: klavye/fare kancası arayüz iş parçacığında değil, kendi iş parçacığında",
                $"kanca iş parçacığı {InputHooks.Shared.ThreadManagedId}, arayüz {uiThread}");
            await ResetMatcher();
            input.Text = "";
            var before = InputHooks.Shared.KeyEvents;
            InputHooks.Shared.ResetLatency();
            var typing = Task.Run(async () => { await Task.Delay(250); Native.TypeText("xyz", mark: false); });
            Thread.Sleep(1500);   // arayüz iş parçacığı bilerek meşgul
            var during = InputHooks.Shared.KeyEvents - before;
            var latency = InputHooks.Shared.MaxLatencyMs;
            await typing;
            await WaitFor(() => input.Text == "xyz", 2000);
            r.Check(during >= 6 && latency < 250 && input.Text == "xyz",
                "giriş katmanı: arayüz 1,5 sn meşgulken tuşlar kancaya gecikmesiz ulaştı, hiçbiri kaybolmadı",
                $"meşgulken görülen olay {during}, en uzun gecikme {latency} ms, kutuda “{input.Text}”");

            // 2) Yeniden kurma (30 sn'de bir / kilit açılınca / uykudan dönünce): önce yenisi, sonra eskisi.
            await ResetMatcher();
            input.Text = "";
            matched = 0;
            var rehooks = InputHooks.Shared.Rehooks;
            InputHooks.Shared.Rehook();
            await WaitFor(() => InputHooks.Shared.Rehooks > rehooks, 2000);
            Native.TypeText("/zir", mark: false);
            await WaitFor(() => input.Text == zir.Content, 4000);
            await Task.Delay(600);
            r.Check(InputHooks.Shared.Rehooks > rehooks && input.Text == zir.Content && matched == 1,
                "giriş katmanı: kancalar yeniden kuruldu; kısayol yine çalıştı ve tam bir kez genişledi",
                $"yeniden kurma {rehooks}→{InputHooks.Shared.Rehooks}, kutuda “{input.Text}”, eşleşme {matched}");

            // 3) Genişletme sürerken yazılanlar bekletilip yanıttan sonra gönderilir.
            await ResetMatcher();
            input.Text = "";
            matched = 0;
            const string heldText = "Ziraat TR00 0000 0000 merhaba";
            Native.TypeText("/zir merhaba", mark: false);
            await WaitFor(() => input.Text == heldText, 4000);
            r.Check(input.Text == heldText && keyboard.LastReplayed == 8 && matched == 1,
                "Hazır Yanıtlar: genişletme sürerken yazılan tuşlar bekletildi, yanıttan SONRA sırayla gönderildi",
                $"kutuda “{input.Text}”, bekletilen {keyboard.LastReplayed}, eşleşme {matched}");
            await Task.Delay(700);
            r.Check(ClipboardText() == "önceki pano", "Hazır Yanıtlar: bekletmeli genişletmeden sonra pano geri geldi", $"panoda “{ClipboardText()}”");

            // 3b) Genişletme bitmeden kullanıcı bir şey kopyalarsa geri koyma onu ezmez.
            await ResetMatcher();
            input.Text = "";
            Native.TypeText("/zir", mark: false);
            await WaitFor(() => input.Text == zir.Content, 4000);
            ClipboardSnapshot.TrySetText("kullanıcının yeni kopyası");
            await Task.Delay(900);
            r.Check(ClipboardText() == "kullanıcının yeni kopyası",
                "Hazır Yanıtlar: genişletme sırasında kullanıcının yaptığı yeni kopya korunuyor (eski pano onu ezmedi)", $"panoda “{ClipboardText()}”");

            // 4) Pano kapısı: Noktalama ve Hazır Yanıtlar aynı anda → sırayla.
            ClipboardSnapshot.TrySetText("önceki pano");
            await ResetMatcher();
            input.Text = "ich bin da. du auch?";
            input.Focus();
            input.SelectAll();
            await Task.Delay(250);
            var waits = ClipboardGate.Waits;
            string fixResult;
            using (var fixer = new SentenceFixer())
            {
                var fixTask = fixer.RunAsync();
                var expandTask = Expander.ExpandAsync(new ReplyMatch(Guid.NewGuid(), "EK", 0, null), keyboard);
                fixResult = await fixTask;
                await expandTask;
            }
            await Task.Delay(300);
            r.Check(fixResult == "düzeltildi" && input.Text == "Ich bin da Du auchEK" && ClipboardText() == "önceki pano" && ClipboardGate.Waits > waits,
                "pano kapısı: Noktalama ile Hazır Yanıtlar aynı anda → sırayla çalıştı, doğru metinler yapıştırıldı, pano geri geldi",
                $"noktalama {fixResult}, kutuda “{input.Text}”, panoda “{ClipboardText()}”, bekleyen {ClipboardGate.Waits - waits}");

            // 5) OtoTıklayıcı: gerçek İleri tuşu (XButton2) → sol tıklar sınama penceresine; tetik uygulamaya gitmez.
            repeater = new Repeater(new RepeaterSettings
            {
                Enabled = false, Trigger = RepeaterInput.Mouse(4), Output = RepeaterInput.Mouse(0), Mode = RepeaterMode.Toggle, Rate = 25,
            }, Path.Combine(dir, "veri", "ototiklayici-uyum.json"));
            repeater.Start();
            repeater.Enabled = true;
            InputHooks.Shared.Sync();
            r.Check(repeater.HookReady && !repeater.HookFailed, "OtoTıklayıcı: ortak giriş katmanına bağlandı (fare kancası hazır, ayrı kanca iş parçacığı yok)");
            target.UpdateLayout();
            var center = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
            RepeaterNative.SetCursorPos((int)center.X, (int)center.Y);
            await Task.Delay(150);
            RepeaterNative.GetCursorPos(out var cursor);
            var under = RepeaterNative.WindowFromPoint(cursor);
            var cursorReady = under == hwnd || Native.GetAncestor(under, 2) == hwnd;
            if (!cursorReady) r.Note("OtoTıklayıcı ve tıklama sınamaları ATLANDI: imleç sınama penceresinin üzerine getirilemedi.");
            else
            {
                clicks = 0;
                xbuttons = 0;
                await UserPress(RepeaterInput.Mouse(4));
                await Task.Delay(800);
                var repeating = repeater.IsRepeating;
                await UserPress(RepeaterInput.Mouse(4));
                await Task.Delay(300);
                r.Check(repeating && !repeater.IsRepeating && clicks is >= 10 and <= 40 && xbuttons == 0,
                    "OtoTıklayıcı: gerçek İleri yan tuşuyla aç/kapa; 0,8 sn'de sol tıklar pencereye düştü, tetik uygulamaya gitmedi",
                    $"tık {clicks}, pencereye ulaşan İleri tuşu {xbuttons}, son tekrar {repeater.LastRun?.Count}");

                // 6) Kullanıcının tıklaması kısayolu yarıda keser; OtoTıklayıcı'nın (işaretli) tıkları kesmez.
                input.Focus();
                await ResetMatcher();
                input.Text = "";
                matched = 0;
                Native.TypeText("/zi", mark: false);
                await Task.Delay(150);
                await UserPress(RepeaterInput.Mouse(0));
                await Task.Delay(150);
                Native.TypeText("r", mark: false);
                await Task.Delay(700);
                var afterUserClick = input.Text;
                var userMatched = matched;
                r.Check(afterUserClick == "/zir" && userMatched == 0,
                    "Hazır Yanıtlar: kısayolun ortasında kullanıcı tıklayınca genişletmedi (Mac'teki gibi)", $"kutuda “{afterUserClick}”, eşleşme {userMatched}");
                await ResetMatcher();
                input.Text = "";
                matched = 0;
                Native.TypeText("/zi", mark: false);
                await Task.Delay(150);
                for (var i = 0; i < 3; i++)
                {
                    RepeaterOutput.SendRaw(RepeaterInput.Mouse(0), true, mark: true);
                    RepeaterOutput.SendRaw(RepeaterInput.Mouse(0), false, mark: true);
                    await Task.Delay(40);
                }
                await Task.Delay(150);
                Native.TypeText("r", mark: false);
                await WaitFor(() => input.Text == zir.Content, 3000);
                r.Check(input.Text == zir.Content && matched == 1,
                    "Hazır Yanıtlar: OtoTıklayıcı'nın tıkları (Gözcü işaretli) kısayolu bozmadı", $"kutuda “{input.Text}”, eşleşme {matched}");
            }

            // 7) Klavye tetiği F9, tekrarlanan 'A': tetik yutulur, tekrarlar yanıt kısayolunu (“/aa”) tetiklemez.
            repeater.Trigger = RepeaterInput.Key(0x78);
            repeater.Output = RepeaterInput.Key('A');
            InputHooks.Shared.Sync();
            input.Focus();
            await ResetMatcher();
            input.Text = "";
            matched = 0;
            f9 = 0;
            Native.TypeText("/", mark: false);
            await Task.Delay(150);
            await UserPress(RepeaterInput.Key(0x78));
            await Task.Delay(600);
            var keyRepeating = repeater.IsRepeating;
            await UserPress(RepeaterInput.Key(0x78));
            await Task.Delay(400);
            var typed = input.Text;
            r.Check(keyRepeating && !repeater.IsRepeating && typed.Length >= 6 && typed[0] == '/' && typed.Skip(1).All(c => c is 'a' or 'A') && matched == 0 && f9 == 0,
                "OtoTıklayıcı: klavye tetiği (F9) yutuldu, 'A' tekrarlandı; tekrarlar Hazır Yanıtlar'ı (“/aa”) tetiklemedi",
                $"kutuda “{typed}”, eşleşme {matched}, pencereye ulaşan F9 {f9}");
            r.Check(InputConflicts.ForSentence(Shortcut.Parse("F9")!, repeater) is not null && InputConflicts.ForSentence(Shortcut.Default, repeater) is null,
                "Noktalama: OtoTıklayıcı'nın başlatan tuşu (F9) kısayol yapılamaz, Ctrl+Alt+N olur");

            // 8) OtoTıklayıcı sayfası (Mac düzeni): "Başlat" düğmesi yok, durum ve atama metinleri Mac'teki gibi.
            var pageWindow = new Window { Title = "OtoTıklayıcı sayfası — sınama", Width = 720, Height = 560, Left = 80, Top = 40, ShowActivated = false };
            var page = new RepeaterPage(repeater);
            pageWindow.Content = new ScrollViewer { Content = page, Padding = new Thickness(20) };
            pageWindow.Show();
            await Task.Delay(300);
            var texts = LogicalDescendants(page).OfType<TextBlock>().Select(t => t.Text).ToList();
            var buttons = LogicalDescendants(page).OfType<Button>().ToList();
            var hasStart = buttons.Any(b => b.Content is string s && s == "Başlat" || LogicalDescendants(b).OfType<TextBlock>().Any(t => t.Text == "Başlat"));
            var expectedTexts = new[] { "OtoTıklayıcı", "Durum", "Atama", "Başlatan tuş", "Tekrarlanacak giriş", "Tekrarlama", "Çalışma biçimi", "Saniyedeki tekrar", "Hazır" };
            var missing = expectedTexts.Where(t => !texts.Contains(t)).ToList();
            r.Check(!hasStart && missing.Count == 0, "OtoTıklayıcı sayfası: Mac düzeni ve metinleri; tıklamayı kendine çeken “Başlat” düğmesi yok",
                missing.Count == 0 ? "" : "eksik: " + string.Join(", ", missing));
            SavePng((FrameworkElement)pageWindow.Content, Path.Combine(dir, "ototiklayici-uyum.png"));
            pageWindow.Close();
        }
        finally
        {
            repeater?.Dispose();
            keyboard.Dispose();
            InputConflicts.Sentence = null;
            window.Close();
        }
    }

    /// <summary>Ayrılmış kısayollar ve araçlar arası tuş çakışmaları (canlı değil).</summary>
    static void ConflictChecks(Report r)
    {
        var ctrlV = new Shortcut(true, false, false, false, 'V');
        string? applied;
        bool active;
        using (var fixer = new SentenceFixer())
        {
            applied = fixer.Apply(true, ctrlV);
            active = fixer.Active is not null;
        }
        r.Check(Shortcut.Parse("Ctrl+V") is null && Shortcut.Parse("Alt+F4") is null && Shortcut.Parse("Ctrl+Shift+V") is not null
                && applied == ctrlV.Reserved && !active,
            "Noktalama: Ctrl+V / Alt+F4 gibi Windows kısayolları genel kısayol yapılamaz (yapıştırma ele geçirilmez)", applied ?? "");
        var f8 = Shortcut.Parse("F8");
        r.Check(InputConflicts.ForRepeater(RepeaterInput.Key(0x77), f8) is not null
                && InputConflicts.ForRepeater(RepeaterInput.Key(0x77), Shortcut.Parse("Ctrl+Alt+F8")) is null
                && InputConflicts.ForRepeater(RepeaterInput.Mouse(4), f8) is null,
            "OtoTıklayıcı ↔ Noktalama: aynı yalın F tuşu ikisine birden atanamaz; değiştiricili kısayol ve fare tuşu serbest");
    }

    /// <summary>
    /// ffmpeg gibi alt süreçler iş nesnesinde: Gözcü zorla kapatılınca (çökme gibi, ProcessExit çalışmadan) onlar da kapanır.
    /// Gözcü'nün kendisi gizli bayrakla yardımcı olarak başlatılır; yardımcı alt süreç açıp iş nesnesine bağlar, sonra öldürülür.
    /// </summary>
    static async Task JobTest(Report r)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) { r.Note("iş nesnesi sınaması ATLANDI: süreç yolu yok."); return; }
        var info = new ProcessStartInfo(exe, ChildProcessJob.ProofFlag) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        using var helper = Process.Start(info);
        if (helper is null) { r.Check(false, "iş nesnesi: yardımcı süreç başlatılamadı"); return; }
        string? line = null;
        var read = helper.StandardOutput.ReadLineAsync();
        if (await Task.WhenAny(read, Task.Delay(15000)) == read) line = await read;
        var parts = line?.Split(' ') ?? [];
        if (parts.Length != 2 || !int.TryParse(parts[0], out var pid))
        {
            r.Check(false, "iş nesnesi: yardımcı alt süreç kimliğini bildirmedi", line ?? "yanıt yok");
            try { helper.Kill(entireProcessTree: true); } catch { }
            return;
        }
        Process? child = null;
        try { child = Process.GetProcessById(pid); } catch { }
        try { helper.Kill(); } catch { }   // yalnız yardımcı: çöken Gözcü gibi
        var died = child is null || await Task.Run(() => child.WaitForExit(5000));
        r.Check(parts[1] == "bagli" && child is not null && died,
            "Video Kırpıcı: alt süreçler (ffmpeg) iş nesnesinde; Gözcü zorla kapatılınca onlar da kapandı (sahipsiz ffmpeg kalmaz)",
            $"alt süreç {pid} ({parts[1]}), kapandı: {died}");
        if (child is not null && !died) { try { child.Kill(entireProcessTree: true); } catch { } }
        child?.Dispose();
    }
}
