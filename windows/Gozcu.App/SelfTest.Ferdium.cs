using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);

    /// <summary>
    /// Sahibin kurulumu: Ferdium'da 5 WhatsApp hesabı. Electron ile kurulan birebir yapı kopyası (windows/sinama/ferdium):
    /// tek pencere, hesap başına &lt;webview&gt;, gizli hesaplar AYNI yerde z-index ile altta. Beklenen (Mac'teki gibi):
    /// her hesapta başlık numarası ve liste işaretleri o hesabın; hesap ya da sohbet değişince kart numarası hemen değişir;
    /// gizli hesaptaki değişiklik karta yansımaz; odak Ferdium'un kendi kabuğundayken bile başka hesabın numarası okunmaz.
    /// </summary>
    static async Task FerdiumTest(Report r, string dir)
    {
        var harness = Environment.GetEnvironmentVariable("GOZCU_SINAMA_FERDIUM");
        var exe = string.IsNullOrEmpty(harness) ? null : Path.Combine(harness, "Ferdium.exe");
        if (exe is null || !File.Exists(exe))
        {
            if (Environment.GetEnvironmentVariable("CI") is null) r.Note("Ferdium kopyası yok (GOZCU_SINAMA_FERDIUM): 5 hesap sınaması atlandı");
            else r.Check(false, "Ferdium kopyası (5 hesap) bulunamadı", harness ?? "GOZCU_SINAMA_FERDIUM yok");
            return;
        }
        var work = Path.Combine(Path.GetTempPath(), "gozcu-ferdium-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        var page = Path.Combine(work, "wa.html");
        await using (var res = typeof(SelfTest).Assembly.GetManifestResourceStream("wa-sinama.html")!)
        await using (var file = File.Create(page)) await res.CopyToAsync(file);
        var control = Path.Combine(work, "komut.txt");
        var sequence = 0;
        var started = DateTime.Now;
        string[] names = ["Mia", "Destek", "Satış", "Yedek", "Hesap 5"];
        static string Canon(string? phone) => phone is null ? "" : PaydaPhone.Canonical(phone);
        static string Mask(string? phone) => phone is { Length: > 2 } p ? "…" + p[^2..] : "yok";
        static string Header(int n) => $"+41 79 84{n} 79 5{n}";
        static string[] Rows(int n) => [$"+41 78 90{n} 03 8{n}", $"+41 79 66{n} 40 13", $"+90 505 99{n} 58 41", $"+41 79 25{n} 53 46", $"+41 78 67{n} 98 01"];

        async Task<bool> Command(string text)
        {
            var seq = (++sequence).ToString();
            File.WriteAllText(control, seq + " " + text);
            for (var i = 0; i < 60; i++)
            {
                await Task.Delay(50);
                try
                {
                    var ack = File.Exists(control + ".ok") ? File.ReadAllText(control + ".ok") : "";
                    if (ack.Split(' ')[0] == seq) return !ack.Contains("hata");
                }
                catch { }
            }
            return false;
        }
        static async Task<bool> WaitTitle(IntPtr hwnd, string prefix)
        {
            for (var i = 0; i < 60; i++)
            {
                if (Native.WindowTitle(hwnd).StartsWith(prefix, StringComparison.Ordinal)) return true;
                await Task.Delay(50);
            }
            return false;
        }
        // İzleyici gibi art arda okur; okunan HER numara kaydedilir (başka hesabın numarası bir an bile görünmemeli).
        static async Task<(ChatIdentity? Chat, List<string> Seen)> ReadUntil(IntPtr hwnd, Func<ChatIdentity?, bool> done, int tries = 20)
        {
            var seen = new List<string>();
            ChatIdentity? chat = null;
            for (var i = 0; i < tries; i++)
            {
                try { chat = await Task.Run(() => ChatReader.Read(hwnd, refreshHeader: true)); } catch { chat = null; }
                if (chat?.Phone is { } p) seen.Add(Canon(p));
                if (done(chat)) break;
                await Task.Delay(120);
            }
            return (chat, seen);
        }
        // Gerçek fare tıklaması (kullanıcının kenar çubuğuna tıklaması gibi).
        static async Task Click(IntPtr hwnd, string name)
        {
            var frame = await Task.Run(() =>
            {
                var element = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, name));
                return element?.Current.BoundingRectangle ?? Rect.Empty;
            });
            if (frame.IsEmpty) throw new InvalidOperationException(name + " bulunamadı");
            Native.SetForegroundWindow(hwnd);
            SetCursorPos((int)(frame.X + frame.Width / 2), (int)(frame.Y + frame.Height / 2));
            await Task.Delay(80);
            mouse_event(0x0002, 0, 0, 0, IntPtr.Zero);
            await Task.Delay(40);
            mouse_event(0x0004, 0, 0, 0, IntPtr.Zero);
        }
        async Task<(Rect Window, List<ChatListRow> Rows)?> ListUntil(IntPtr hwnd, int n)
        {
            var expected = Rows(n).Select(Canon).ToList();
            (Rect Window, List<ChatListRow> Rows)? list = null;
            for (var i = 0; i < 14; i++)
            {
                try { list = await Task.Run(() => ChatReader.ListRows(hwnd)); } catch { list = null; }
                if (list?.Rows.Select(x => Canon(x.Phone)).SequenceEqual(expected) == true) break;
                await Task.Delay(150);
            }
            return list;
        }
        bool ListIs((Rect Window, List<ChatListRow> Rows)? list, int n) =>
            list?.Rows.Select(x => Canon(x.Phone)).SequenceEqual(Rows(n).Select(Canon)) == true;
        string ListText((Rect Window, List<ChatListRow> Rows)? list) =>
            string.Join(",", list?.Rows.Select(x => Mask(x.Phone)) ?? []) + " · " + ChatReader.LastListTrace;

        try
        {
            ChatReader.ForgetPages();
            Process.Start(new ProcessStartInfo(exe, $"--sayfa=\"{page}\" --komut=\"{control}\"") { UseShellExecute = false, WorkingDirectory = harness });
            var hwnd = IntPtr.Zero;
            for (var i = 0; i < 100 && hwnd == IntPtr.Zero; i++)
            {
                await Task.Delay(250);
                foreach (var p in Process.GetProcessesByName("Ferdium"))
                    try
                    {
                        p.Refresh();
                        if (p.MainWindowHandle != IntPtr.Zero && Native.WindowTitle(p.MainWindowHandle).StartsWith("Ferdium - ", StringComparison.Ordinal))
                        { hwnd = p.MainWindowHandle; break; }
                    }
                    catch { }
            }
            r.Check(hwnd != IntPtr.Zero, "Ferdium kopyası açıldı (5 WhatsApp hesabı, gizli hesaplar aynı yerde z-index ile altta)",
                hwnd == IntPtr.Zero ? "pencere yok" : Native.WindowTitle(hwnd));
            if (hwnd == IntPtr.Zero) return;
            Native.SetForegroundWindow(hwnd);
            r.Check(ChatReader.ChatApp(hwnd) is { App: "Ferdium" }, "Ferdium sohbet uygulaması sayıldı");
            var (first, _) = await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Header(1)), 100);
            r.Check(Canon(first?.Phone) == Canon(Header(1)), "açılışta 1. hesabın başlığı okundu", $"{Mask(first?.Phone)} · {ChatReader.LastTrace}");
            await Task.Delay(1500); // gizli hesapların sayfaları da yüklensin

            // 1) Kenar çubuğuyla 5 hesabı sırayla gez: başlık + liste o hesabın; geçişte başka hesabın numarası hiç okunmasın.
            var wrongHeader = new List<string>();
            var wrongList = new List<string>();
            var leaks = new List<string>();
            var times = new List<long>();
            for (var n = 1; n <= 5; n++)
            {
                if (n > 1) await Click(hwnd, $"sekme {n}");
                var titled = await WaitTitle(hwnd, $"Ferdium - {names[n - 1]}");
                var (chat, seen) = await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Header(n)));
                leaks.AddRange(seen.Where(p => p != Canon(Header(n))).Select(p => $"{n}. hesapta …{p[^2..]}"));
                if (!titled || Canon(chat?.Phone) != Canon(Header(n)) || chat?.AccountKey != names[n - 1])
                    wrongHeader.Add($"{n}: {(titled ? "" : "başlık değişmedi, ")}{Mask(chat?.Phone)} hesap '{chat?.AccountKey}' · {ChatReader.LastTrace}");
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < 3; i++) await Task.Run(() => ChatReader.Read(hwnd));
                times.Add(watch.ElapsedMilliseconds / 3);
                var list = await ListUntil(hwnd, n);
                if (!ListIs(list, n)) wrongList.Add($"{n}: {ListText(list)}");
            }
            r.Check(wrongHeader.Count == 0, "5 hesabın HER BİRİNDE (kenar çubuğuyla geçiş) başlıktaki numara o hesabın, gizli hesaplarınki değil",
                wrongHeader.Count == 0 ? ChatReader.LastTrace : string.Join(" | ", wrongHeader));
            r.Check(leaks.Count == 0, "hesap geçişinde başka hesabın numarası bir an bile okunmadı", string.Join(", ", leaks));
            r.Check(wrongList.Count == 0, "5 hesabın her birinde liste işaretleri o hesabın satırlarından (gizli hesaplar karışmadı)",
                wrongList.Count == 0 ? ChatReader.LastListTrace : string.Join(" | ", wrongList));
            r.Check(times.Count == 5 && times.Max() < 300, "Ferdium'da başlık okuma hızlı (yalnız açık hesabın içinde)",
                $"hesap başına ortalama {string.Join("/", times)} ms");

            // 2) Açık hesapta (ağaçta en sonda OLMAYAN 2. hesap) başka sohbete geç: sonda hemen fark etmeli, numara değişmeli.
            await Click(hwnd, "sekme 2");
            await WaitTitle(hwnd, "Ferdium - Destek");
            var (before, _) = await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Header(2)));
            var sent = await Command("sohbet 2 1");
            var probeSaw = false;
            var probeWatch = Stopwatch.StartNew();
            for (var i = 0; i < 30 && !probeSaw; i++)
            {
                probeSaw = await Task.Run(() => ChatReader.HeaderLikelyChanged(hwnd));
                if (!probeSaw) await Task.Delay(30);
            }
            var probeMs = probeWatch.ElapsedMilliseconds;
            var (changed, seenChange) = await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Rows(2)[1]));
            r.Check(sent && Canon(before?.Phone) == Canon(Header(2)) && probeSaw && Canon(changed?.Phone) == Canon(Rows(2)[1])
                    && seenChange.All(p => p == Canon(Header(2)) || p == Canon(Rows(2)[1])),
                "açık hesapta başka sohbete geçince değişiklik hemen fark edildi ve kart numarası değişti",
                $"sonda {probeMs} ms · {Mask(before?.Phone)} → {Mask(changed?.Phone)} · {ChatReader.LastTrace}");

            // 3) Gizli hesapta sohbet değişir (4. hesapta sayfanın 5. satırı = Rows(4)[3]): açık hesabın kartı etkilenmemeli.
            sent = await Command("sohbet 4 4");
            await Task.Delay(400);
            var (still, seenHidden) = await ReadUntil(hwnd, _ => false, 4);
            r.Check(sent && Canon(still?.Phone) == Canon(Rows(2)[1]) && seenHidden.All(p => p == Canon(Rows(2)[1])),
                "gizli hesapta sohbet değişince açık hesabın kartı etkilenmedi", $"{Mask(still?.Phone)} · {ChatReader.LastTrace}");

            // 4) Odak Ferdium'un kendi kabuğunda, hafıza YOK (en zor durum): görüntü teyidi / isabet testi; yanlış numara asla.
            ChatReader.ForgetPages();
            sent = await Command("hesap 3 odaksiz");
            await WaitTitle(hwnd, "Ferdium - Satış");
            var (shell, seenShell) = await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Header(3)), 30);
            var shellWrong = seenShell.Where(p => p != Canon(Header(3))).Select(p => "…" + p[^2..]).ToList();
            var shellTrace = ChatReader.LastTrace;
            r.Check(!shellTrace.Contains("sayfa: odak"), "odak gerçekten Ferdium kabuğunda (odaksız yol sınanıyor)", shellTrace);
            r.Check(sent && Canon(shell?.Phone) == Canon(Header(3)) && shellWrong.Count == 0
                    && (shellTrace.Contains("görüntü teyidi") || shellTrace.Contains("isabet testi")),
                "odak Ferdium kabuğundayken (hafıza yok) açık hesap görüntü/isabet testiyle bulundu, başka hesabın numarası okunmadı",
                $"{Mask(shell?.Phone)} {(shellWrong.Count > 0 ? "YANLIŞ: " + string.Join(",", shellWrong) + " " : "")}· {ChatReader.LastTrace}");
            var shellList = await ListUntil(hwnd, 3);
            r.Check(ListIs(shellList, 3), "odak kabuktayken liste işaretleri de açık hesabın", ListText(shellList));

            // 5) Hafıza: odakla görülen hesap, sonra odak kabuktayken de hemen bilinir.
            await Click(hwnd, "sekme 4");
            await WaitTitle(hwnd, "Ferdium - Yedek");
            await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Rows(4)[3]));
            await Task.Delay(250);
            await Task.Run(() => ChatReader.Read(hwnd));
            await Click(hwnd, "sekme 1");
            await WaitTitle(hwnd, "Ferdium - Mia");
            await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Header(1)));
            sent = await Command("hesap 4 odaksiz");
            await WaitTitle(hwnd, "Ferdium - Yedek");
            var (remembered, seenMemory) = await ReadUntil(hwnd, c => Canon(c?.Phone) == Canon(Rows(4)[3]), 12);
            r.Check(sent && Canon(remembered?.Phone) == Canon(Rows(4)[3]) && seenMemory.All(p => p == Canon(Rows(4)[3]))
                    && ChatReader.LastTrace.Contains("hafıza"),
                "odak kabuktayken daha önce görülen hesap hemen bulundu (gizli hesapta açılan sohbet de doğru)",
                $"{Mask(remembered?.Phone)} · {ChatReader.LastTrace}");

            // 6) Kanıt: açık hesabın liste işaretleri çizilmiş Ferdium ekranı.
            var shown = await ListUntil(hwnd, 4);
            if (shown is { } l && l.Rows.Count > 0)
            {
                var service = PreviewService(false);
                var statuses = new[] { new PaydaListStatus(ListStatusKind.Customer, 3), new PaydaListStatus(ListStatusKind.New),
                    new PaydaListStatus(ListStatusKind.TimeWaster, 1), new PaydaListStatus(ListStatusKind.Customer, 1), new PaydaListStatus(ListStatusKind.BlockSuggested, 2) };
                for (var i = 0; i < l.Rows.Count && i < statuses.Length; i++) service.SetListEntryForPreview(l.Rows[i].Phone, statuses[i], null);
                var overlay = new ListOverlay(service, () => true);
                overlay.Apply(hwnd, l);
                await Task.Delay(700);
                try
                {
                    var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                    using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
                    using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
                    bitmap.Save(Path.Combine(dir, "ferdium-5-hesap.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                catch (Exception e) { r.Note("Ferdium görüntüsü alınamadı: " + e.Message); }
                r.Check(overlay.BadgeCount == Math.Min(l.Rows.Count, statuses.Length), "Ferdium'da liste işaretleri açık hesabın satırlarına çizildi",
                    $"{overlay.BadgeCount} işaret");
                overlay.Close();
            }

            // 7) Tanı paketi çok hesaplı pencereyi anlatıyor (numara/ad yok).
            var dump = await Task.Run(() => ChatDiagnostics.Dump(hwnd));
            try { File.WriteAllText(Path.Combine(dir, "tani-paketi-ferdium.txt"), dump); } catch { }
            r.Check(dump.Contains("üst üste sayfalar") && !dump.Contains("79 84") && !dump.Contains("Anna"),
                "tanı paketi Ferdium'daki üst üste hesapları gösteriyor (numara yok)", dump.Split('\n').FirstOrDefault(x => x.StartsWith("açık sayfa")) ?? "");

            // 8) EFE videosu (9 Ara 2026): servis küçültülmüş (%75), başlığın hemen altında "Bugün" ayırıcısı ve "Engelle"
            //    düğmesi. 3.4.0 başlıktaki numaraya ulaşamayınca "Bugün"ü kişi adı sandı (kaydedilen numara her sohbete yapıştı).
            //    İki başlık biçimi: "derin" (metin derinde, önünde yüzlerce boyutsuz düğüm) ve "simge" (düğme adı
            //    "default-user +41 …" diye başlar). Beklenen: kayıtlı kişide ADI, kayıtsızda NUMARASI; gün/düğme yazısı hiç.
            var badNames = new List<string>();
            async Task<(ChatIdentity? Chat, List<string> Seen)> ReadWatching(Func<ChatIdentity?, bool> done)
            {
                var seen = new List<string>();
                ChatIdentity? chat = null;
                for (var i = 0; i < 25; i++)
                {
                    try { chat = await Task.Run(() => ChatReader.Read(hwnd, refreshHeader: true)); } catch { chat = null; }
                    if (chat?.Phone is { } p) seen.Add(Canon(p));
                    if (chat?.ChatName is { } name && (ChatHeader.NotAName(name) || name.Contains("Kişilere", StringComparison.Ordinal)
                            || name is "Listeye ekle" or "Görüntülü arama" or "Profil ayrıntıları"))
                        badNames.Add(name);
                    if (done(chat)) break;
                    await Task.Delay(120);
                }
                return (chat, seen);
            }
            async Task RealLayout(int n, string mode)
            {
                await Click(hwnd, $"sekme {n}");
                await WaitTitle(hwnd, $"Ferdium - {names[n - 1]}");
                var (before, _) = await ReadUntil(hwnd, c => c?.Phone is not null, 10);
                var real = await Command($"gercekci {n} {mode}");
                await Task.Delay(300);
                var savedSent = await Command($"sohbet {n} 3");
                var (savedChat, savedSeen) = await ReadWatching(c => c?.ChatName == "Anna Müller");
                var savedTrace = ChatReader.LastTrace;
                r.Check(real && savedSent && savedChat?.ChatName == "Anna Müller" && savedChat.Phone is null
                        && savedSeen.All(p => p == Canon(before?.Phone)),
                    $"[{mode}] küçültülmüş sayfada (başlık altında \"Bugün\" / \"Engelle\") kayıtlı kişinin ADI okundu",
                    $"ad {(savedChat?.ChatName is { } sn ? (ChatHeader.NotAName(sn) ? "GÜN/DÜĞME YAZISI" : sn == "Anna Müller" ? "doğru" : "başka") : "yok")}"
                    + $"{(real && savedSent ? "" : " · KOMUT ONAYI GELMEDİ")}"
                    + $"{(savedSeen.Any(p => p != Canon(before?.Phone)) ? " · ARADA GÖRÜLEN: " + string.Join(",", savedSeen.Distinct().Select(p => "…" + p[^2..])) : "")} · {savedTrace}");
                var phoneSent = await Command($"sohbet {n} 1");
                var (phoneChat, phoneSeen) = await ReadWatching(c => Canon(c?.Phone) == Canon(Rows(n)[1]));
                r.Check(phoneSent && Canon(phoneChat?.Phone) == Canon(Rows(n)[1]) && phoneSeen.All(p => p == Canon(Rows(n)[1])),
                    $"[{mode}] küçültülmüş sayfada kayıtsız kişinin NUMARASI okundu",
                    $"{Mask(phoneChat?.Phone)}{(phoneSent ? "" : " · KOMUT ONAYI GELMEDİ")}"
                    + $"{(phoneSeen.Any(p => p != Canon(Rows(n)[1])) ? " · ARADA GÖRÜLEN: " + string.Join(",", phoneSeen.Distinct().Select(p => "…" + p[^2..])) : "")} · {ChatReader.LastTrace}");
            }
            await RealLayout(2, "derin");
            await RealLayout(5, "simge");
            await RealLayout(3, "dar");
            r.Check(badNames.Count == 0, "\"Bugün\" / \"Engelle\" / başlık düğmesi yazısı hiçbir okumada kişi adı sayılmadı",
                badNames.Count == 0 ? "" : string.Join(", ", badNames.Distinct()));

            // 9) Kaynak (Alpin'in makinesi, 10 Ara 2026: fan): kullanıcı dokunmazken sayfaya sorulmuyor; dokununca hemen okunuyor.
            await IdleCostTest(r, hwnd, Command);

            // 10) Telegram servisi: açık kişi sayfanın adresinden (K) ya da açık profil satırından (A) okunur; mesajlardaki "@ad" alınmaz.
            await Click(hwnd, "sekme 1");
            await WaitTitle(hwnd, "Ferdium - Mia");
            var tgSent = await Command("telegram 1 k @AliVeli");
            var (tgK, _) = await ReadUntil(hwnd, c => c?.Phone == "@AliVeli", 40);
            r.Check(tgSent && tgK is { Phone: "@AliVeli", IsTelegram: true }, "Telegram Web (K): açık kişinin kullanıcı adı adresten okundu",
                $"{PaydaPhone.Mask(tgK?.Phone)} · {ChatReader.LastTrace}");
            await Command("tgkisi 1 @bora_99");
            var (tgNext, _) = await ReadUntil(hwnd, c => c?.Phone == "@bora_99", 20);
            r.Check(tgNext?.Phone == "@bora_99", "Telegram Web: başka sohbete geçince kullanıcı adı değişti", PaydaPhone.Mask(tgNext?.Phone));
            await Command("telegram 1 a 123456789");
            var (tgA, _) = await ReadUntil(hwnd, c => c?.PeerId == "123456789", 40);
            r.Check(tgA is { Phone: null, PeerId: "123456789" }, "Telegram Web (A): profil kapalıyken kişi kimliği okundu, mesajdaki \"@ad\" kişi sanılmadı",
                $"{PaydaPhone.Mask(tgA?.Phone)} · {ChatReader.LastTrace}");
            await Command("tgkisi 1 123456789 AliVeli");
            var (tgProfile, _) = await ReadUntil(hwnd, c => c?.Phone is not null, 40);
            r.Check(tgProfile is { Phone: "@AliVeli", PeerId: "123456789" }, "Telegram Web (A): açık profildeki satırdan kullanıcı adı okundu",
                $"{PaydaPhone.Mask(tgProfile?.Phone)} · {ChatReader.LastTrace}");
            await Command("tgkisi 1 555666777 gecis");
            // Adres değişene kadarki okumalar hâlâ önceki kişidir ve onun adını taşır (doğru); yeni kimlikte önceki ad OLMAMALI.
            var tgSeen = new List<string>();
            var (tgSwitch, _) = await ReadUntil(hwnd, c => { tgSeen.Add($"{c?.PeerId}:{PaydaPhone.Mask(c?.Phone)}"); return false; }, 12);
            r.Check(tgSwitch is { Phone: null, PeerId: "555666777" } && tgSeen.All(p => !p.StartsWith("555666777:@")),
                "Telegram Web (A): sohbet değişirken önceki kişinin kullanıcı adı yenisine yapışmadı", string.Join(",", tgSeen));
            await Command("tgkisi 1 -1001234567890");
            var (tgGroup, _) = await ReadUntil(hwnd, c => c is { PeerId: null, ChatName: null, Phone: null }, 20);
            r.Check(tgGroup is { PeerId: null, ChatName: null, Phone: null }, "Telegram Web: grup/kanal müşteri sayılmadı");

            // 11) Telegram listesinde etiket: Gözcü'nün Ferdium'a koyduğu GERÇEK user.js satırları işaretler, okuyucu oradan bilir.
            await Command("telegram 1 k @AliVeli");
            await ReadUntil(hwnd, c => c?.Phone == "@AliVeli", 40);
            File.WriteAllText(control + ".js", FerdiumTelegramFix.Script);
            var marked = await Command("tgliste 1");
            async Task<List<ChatListRow>> TelegramRows(string expected)
            {
                List<ChatListRow> rows = [];
                for (var i = 0; i < 40; i++)
                {
                    try { rows = (await Task.Run(() => ChatReader.ListRows(hwnd)))?.Rows ?? []; } catch { rows = []; }
                    if (RowText(rows) == expected) break;
                    await Task.Delay(200);
                }
                return rows;
            }
            static string RowText(List<ChatListRow> rows) => string.Join(" ", rows.Select(x => $"{x.NameKey?.Split('#')[^1]}:{(x.Phone.Length > 0 ? x.Phone : x.Checked ? "yok" : "?")}"));
            const string listed = "4101:@Ali_Veli 4102:@tg__4102 4103:? 4104:@lea_k 4105:?";
            var tgRows = await TelegramRows(listed);
            r.Check(marked && RowText(tgRows) == listed && tgRows.All(x => x.Time == "9:12"),
                "Telegram listesi: kullanıcı adları satırlardan okundu; bot, Kayıtlı Mesajlar ve grup kişi sayılmadı",
                $"{RowText(tgRows)} · saat {string.Join(",", tgRows.Select(x => x.Time ?? "yok"))} · {ChatReader.LastListTrace}{(marked ? "" : " · KOMUT ONAYI GELMEDİ")}");
            {
                var service = PreviewService(false);
                service.SetListEntryForPreview("@ali_veli", new PaydaListStatus(ListStatusKind.TimeWaster, 1), null);
                service.SetListEntryForPreview("@tg__4102", new PaydaListStatus(ListStatusKind.New), null);
                service.SetListEntryForPreview("@lea_k", new PaydaListStatus(ListStatusKind.Customer, 2), null);
                var overlay = new ListOverlay(service, () => true);
                overlay.Apply(hwnd, (new Rect(0, 0, 1280, 820), tgRows));
                await Task.Delay(700);
                try
                {
                    var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
                    using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
                    using (var g = System.Drawing.Graphics.FromImage(bitmap)) g.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
                    bitmap.Save(Path.Combine(dir, "telegram-liste.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                catch (Exception e) { r.Note("Telegram liste görüntüsü alınamadı: " + e.Message); }
                r.Check(overlay.BadgeCount == 3, "Telegram listesi: Boş yapıyor, Yeni ve Müşteri etiketleri çizildi; bilinmeyen kişiye etiket çizilmedi", $"{overlay.BadgeCount} işaret");
                overlay.Close();
            }
            await Command("tgsatir 1 1 4104");
            const string moved = "4101:@Ali_Veli 4104:@lea_k 4103:? 4104:@lea_k 4105:?";
            tgRows = await TelegramRows(moved);
            r.Check(RowText(tgRows) == moved, "Telegram listesi: satır başka kişiye dönünce işareti de değişti", RowText(tgRows));

            // Kullanıcı adı olmayan kişi: K sürümü adrese kimliği yazar, kart Telegram kimliğiyle açılır.
            await Command("tgkisi 1 4102");
            var (tgNameless, _) = await ReadUntil(hwnd, c => c?.PeerId == "4102", 20);
            r.Check(tgNameless is { Phone: "@tg__4102", PeerId: "4102", IsTelegram: true }, "Telegram Web (K): kullanıcı adı olmayan kişi Telegram kimliğiyle tanındı",
                $"{TelegramId.Display(tgNameless?.Phone)} · {ChatReader.LastTrace}");
            await Command("tgkisi 1 @AliVeli");

            // 12) FERDIUM (3.7.0, 26 Ara 2026): çok hesapta okuma 30-80 sn sürüyordu — açık sayfayı ve listeyi bulmak için BÜTÜN
            //     hesapların bütün mesajları taranıyordu. Kalabalık sayfalarda ilk (en pahalı) okuma da hızlı olmalı.
            var loaded = await Command("yuk 500");
            await Task.Delay(2500);
            await Command("hesap 1 odaksiz");
            await Task.Delay(600);
            var search = await Task.Run(() => ChatReader.ComparePageSearch(hwnd));
            r.Check(search.Same && search.NewCount >= names.Length, "kalabalık Ferdium: yeni arama eski tam taramayla aynı sayfaları buluyor",
                $"yeni {search.NewCount} sayfa {search.NewMs} ms · eski {search.OldCount} sayfa {search.OldMs} ms{(loaded ? "" : " · KOMUT ONAYI GELMEDİ")}");
            var listMs = new List<long>();
            var headMs = new List<long>();
            var right = true;
            var traces = "";
            var wrong = "";
            for (var i = 0; i < 3; i++)
            {
                ChatReader.ExpirePageLists();
                var watch = Stopwatch.StartNew();
                var cold = await Task.Run(() => ChatReader.ListRows(hwnd));
                listMs.Add(watch.ElapsedMilliseconds);
                traces = ChatReader.LastListTrace;
                if (RowText(cold?.Rows ?? []) is var coldText && coldText != moved)
                {
                    right = false;
                    wrong += $"{i + 1}. okuma: {coldText} — {await Task.Run(() => ChatReader.DescribeTelegramList(hwnd))} · ";
                }
                ChatReader.ExpirePageLists();
                watch.Restart();
                var open = await Task.Run(() => ChatReader.Read(hwnd, refreshHeader: true));
                headMs.Add(watch.ElapsedMilliseconds);
                right &= open?.Phone == "@AliVeli";
            }
            r.Check(right, "kalabalık Ferdium, odak kenar çubuğunda: liste ve açık kişi doğru okundu", $"{wrong}{traces} · {ChatReader.LastTrace}");
            r.Check(listMs.Max() < 1500 && headMs.Max() < 2500 && search.NewMs < 1000, "kalabalık Ferdium: ilk okuma da hızlı",
                $"liste {string.Join("/", listMs)} ms · başlık {string.Join("/", headMs)} ms");
        }
        catch (Exception e) { r.Check(false, "Ferdium 5 hesap sınaması durdu", e.GetType().Name + ": " + e.Message); }
        finally
        {
            foreach (var p in Process.GetProcessesByName("Ferdium"))
                try { if (p.StartTime >= started.AddSeconds(-2)) p.Kill(true); } catch { }
            await Task.Delay(300);
            try { Directory.Delete(work, true); } catch { }
            ChatReader.ForgetPages();
        }
    }
}
