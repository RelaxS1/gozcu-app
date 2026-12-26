using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Gozcu.Core;
using WinForms = System.Windows.Forms;

namespace Gozcu.App;

/// <summary>
/// Uygulamanın gövdesi: bildirim alanı simgesi, sohbet izleyici (arka plan iş parçacığı + UI Automation), klavye kancası,
/// müşteri kartı ve pencereler.
/// </summary>
public sealed class Shell : IDisposable, IShellHost
{
    readonly Application app;
    readonly Dispatcher ui;
    public AppSettings Settings { get; }
    public PaydaService Service { get; }
    public RepliesStore Replies { get; }
    readonly KeyboardWatcher keyboard;
    readonly CardWindow card;
    /// <summary>Sohbet listesindeki Müşteri / Yeni / Boş yapıyor işaretleri (Mac ile aynı).</summary>
    readonly ListOverlay overlay;
    MainWindow? main;
    Window? dialog;
    bool openingPaydaForm;
    IntPtr returnTo;
    WinForms.NotifyIcon? tray;
    Thread? watcher;
    volatile bool stopping;
    public bool Exiting { get; private set; }
    public Updater Updater { get; }
    readonly SentenceFixer sentences;
    public Shortcut? ActiveSentenceShortcut => sentences.Active;
    /// <summary>
    /// Noktalama kısayolu: OtoTıklayıcı'nın tuşuyla (alçak düzey kanca onu yutar) ya da Gözcü'nün içindeki Ekran Çeviri'nin
    /// birleşimiyle çakışırsa kurulmaz ve nedeni söylenir.
    /// </summary>
    public string? ApplySentence(bool enabled, Shortcut? shortcut)
    {
        if (enabled && shortcut is not null && InputConflicts.ForSentence(shortcut, Repeater.Shared) is { } conflict)
        {
            sentences.Apply(false, null);
            InputConflicts.Sentence = null;
            return conflict;
        }
        var problem = Hotkeys.ApplySentence(sentences, enabled, shortcut);
        InputConflicts.Sentence = sentences.Active;
        return problem;
    }
    /// <summary>Gözcü'nün içindeki Ekran Çeviri (eskiden ayrı program).</summary>
    readonly EkranCeviriServisi translator;
    /// <summary>Tepsi menüsü açılırken öndeki uygulama penceresi (bölge seçiminden sonra odak oraya döner).</summary>
    IntPtr trayTarget;
    string balloonPage = "Payda";
    DispatcherTimer? updateTimer;
    readonly FerdiumFixer ferdium;
    public Task FixFerdiumAsync() => ferdium.CheckAsync();
    /// <summary>Son balon güncelleme uyarısıysa tıklamak güncellemeyi başlatır.</summary>
    bool balloonIsUpdate;
    /// <summary>Görülen sohbet pencereleri (hesap eşleme listesi): MapKey → etiket.</summary>
    public Dictionary<string, string> SeenWindows { get; } = new();

    public Shell(Application app, bool startHidden, Updater updater)
    {
        this.app = app;
        ui = app.Dispatcher;
        Updater = updater;
        Settings = AppSettings.Load();
        Raporlayici.Ayar = Settings;
        Service = new PaydaService(Settings, ui, new DpapiSessionStore());
        Raporlayici.KabukBilgisi = () => new System.Text.Json.Nodes.JsonObject
        {
            ["paydaHazir"] = Service.IsReady,
            ["paydaGirisli"] = Service.IsSignedIn,
            // Pencere ve sözlük arayüz iş parçacığına ait: rapor iş parçacığından oraya sorulur (takılırsa 1 sn'de vazgeçilir).
            ["gorulenPencereler"] = new System.Text.Json.Nodes.JsonArray(ui.Invoke(() => SeenWindows.Values.Distinct().ToArray(),
                System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1)).Select(v => (System.Text.Json.Nodes.JsonNode?)v).ToArray()),
            ["kartGorunur"] = ui.Invoke(() => card.IsVisible, System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1)),
        };
        Replies = new RepliesStore(AppPaths.Replies);
        keyboard = new KeyboardWatcher(ui);
        keyboard.Update(Replies.Library.ActiveReplies);
        Replies.Changed += () => keyboard.Update(Replies.Library.ActiveReplies);
        keyboard.Typed += (text, hwnd) => Service.OnTyped(text, hwnd);
        keyboard.Matched += async (match, hwnd) =>
        {
            var reply = Replies.Library.Replies.FirstOrDefault(r => r.Id == match.ReplyId);
            if (reply is not null) Service.OnReplyUsed(reply, hwnd);
            await Expander.ExpandAsync(match, keyboard);
        };
        keyboard.Install();
        Repeater.Shared.Start();

        card = new CardWindow(Service)
        {
            OpenForm = () => _ = OpenPaydaFormAsync(),
            OpenVoice = OpenVoice,
            OpenReminder = () => OpenDialog("Hatırlatma", ReminderContent.Build(Service, CloseDialog), 480),
            OpenImport = () => OpenDialog("Hazır Yanıtlar’a ekle", new ImportContent(Service, Replies, CloseDialog), 680),
            OpenBlock = mode => OpenDialog("Payda", BlockContent.Build(Service, mode, CloseDialog), 480),
            OpenWantForm = code => _ = OpenPaydaFormAsync(code),
            Placement = Settings.CardPlacement ?? CardPlacement.Standard,
            PlacementChanged = placement => { Settings.CardPlacement = placement; Settings.Save(); },
            HideRequested = HideCard,
            // Güncelleme sessizdir: düğme yalnız kendiliğinden kurulum olmadıysa görünür.
            UpdateAvailable = () => UpdateNeedsClick && Updater.Available is { } u ? (u.Version, Updater.Busy) : null,
            InstallUpdate = InstallUpdate,
            MissingRequirements = () => Requirements.Missing().Count,
            OpenPermissions = () => { ShowMain(); main?.ShowPage("İzinler"); },
        };
        Service.SnippetsChanged += () =>
        {
            var count = Replies.SyncPayda(Service.Snippets);
            if (count > 0) { Log.Write($"Payda'da değişen {count} hazır yanıt güncellendi"); Balloon("Hazır Yanıtlar güncellendi", $"Payda’da değişen {count} metin kısayollarında da yenilendi."); }
        };
        Service.ChatChanged += UpdateCard;
        Service.InUse = () => chatInFront || main?.IsActive == true;
        Service.Changed += () => ui.BeginInvoke(UpdateCard);
        Service.Notify = (title, body, _) => ui.BeginInvoke(() => Balloon(title, body));

        sentences = new SentenceFixer();
        sentences.Ignore = () => InputConflicts.IgnoreSentence(Repeater.Shared, sentences.Active);
        // Okunamayan (ya da artık izin verilmeyen, ör. Ctrl+V) kayıtlı kısayolda Noktalama sessizce kapanmaz: varsayılana döner.
        var savedShortcut = Shortcut.Parse(Settings.SentenceFixShortcut);
        if (savedShortcut is null && !string.IsNullOrWhiteSpace(Settings.SentenceFixShortcut))
            Log.Write($"noktalama: kayıtlı kısayol kullanılamıyor ({Settings.SentenceFixShortcut}); {Shortcut.Default} kullanılıyor");
        if (ApplySentence(Settings.SentenceFixEnabled, savedShortcut ?? Shortcut.Default) is { } sentenceProblem)
            Log.Write("noktalama: " + sentenceProblem);
        // Ekran Çeviri: açılışta yalnız ayar okunur ve "Yazdığımı çevir" kısayolu kaydedilir; çeviri motoru ilk kullanımda kurulur.
        translator = new EkranCeviriServisi((title, body) => ui.BeginInvoke(() => Balloon(title, body, page: "Ekran Çeviri")));
        EkranCeviriServisi.Shared = translator;
        if (translator.ApplyHotkey() is { } translateProblem) Log.Write("ekran çeviri: " + translateProblem);

        CreateTray();
        ferdium = new FerdiumFixer(Settings, (title, body) => Balloon(title, body, page: "Genel"));
        ferdium.Start();
        Service.Start();
        ChatSignals.Install();
        ChatReader.MayOpenTelegramInfo = () => Settings.TelegramInfo && !Settings.TelegramInfoOpened;
        ChatReader.TelegramInfoOpened = () => ui.BeginInvoke(() => { Settings.TelegramInfoOpened = true; Settings.Save(); });
        overlay = new ListOverlay(Service, () => Settings.ShowListBadges);
        overlay.Start();
        StartWatcher();
        if (!Settings.FirstRunDone)
        {
            Settings.FirstRunDone = true;
            Settings.Save();
            ShowMain();
            tray?.ShowBalloonTip(6000, "Gözcü çalışıyor", "Saatin yanındaki simgeden açılır. Payda’ya giriş yapınca sohbet açıkken müşteri kartı görünür.", WinForms.ToolTipIcon.Info);
        }
        else if (!startHidden || Settings.OpenAfterUpdate) ShowMain();
        if (Settings.OpenAfterUpdate) { Settings.OpenAfterUpdate = false; Settings.Save(); }
        if (Settings.LastRunVersion != Updater.CurrentVersion) { Settings.LastRunVersion = Updater.CurrentVersion; Settings.Save(); }
        StartUpdateChecks();
        MigrateEkranCeviri();
        Log.Write("Gözcü başladı " + Updater.CurrentVersion);
    }

    void Balloon(string title, string body, bool update = false, string page = "Payda")
    {
        balloonIsUpdate = update;
        balloonPage = page;
        tray?.ShowBalloonTip(8000, title, body, WinForms.ToolTipIcon.Info);
    }

    /// <summary>Eski ayrı Ekran Çeviri'den geçiş (arka planda): açıksa kapatılır, ayarları ve anahtarı alınır, dosyası
    /// silinir, kullanıcıya bir kez bildirilir. Eski program kısayolu tutuyorduysa Gözcü kısayolu yeniden kaydeder.</summary>
    void MigrateEkranCeviri()
    {
        var folder = translator.Folder;
        Task.Run(() => EkranCeviriGecis.Run(folder)).ContinueWith(task => ui.BeginInvoke(() =>
        {
            if (stopping) return;
            if (task.Exception is { } failure) { Log.Write("ekran çeviri geçişi: " + failure.InnerException?.GetType().Name); return; }
            var result = task.Result;
            if (result.Imported > 0) translator.Reload();
            else if (result.Closed > 0) translator.ApplyHotkey();
            if (result.Notice is { } notice) Balloon(notice.Title, notice.Body, page: "Ekran Çeviri");
        }), TaskScheduler.Default);
    }

    // ---------- Güncelleme ----------

    void StartUpdateChecks()
    {
        // Sahip (2026-12-25): "arkaplanda sessiz kurulum, her seferinde güncellemek zorunda olmak sıkıcı". Yeni sürüm iner ve boş anda
        // kurulur; balon ve "Güncelle" düğmesi yalnız kendiliğinden kurulamadıysa çıkar.
        Updater.Changed += () => ui.BeginInvoke(() => { main?.RenderGeneral(); main?.RenderUpdate(); card.Render(); });
        async void Check()
        {
            if (updateReadyAt is null) await Updater.CheckAsync();
            if (stopping || Updater.Available is not { } u) return;
            if (UpdateNeedsClick && Settings.NotifiedUpdate != u.Version)
            {
                Settings.NotifiedUpdate = u.Version;
                Settings.Save();
                Balloon($"Gözcü {u.Version} kendiliğinden kurulamadı", "Kurmak için bu bildirime tıkla.", update: true);
            }
            if (updateReadyAt is null && await Updater.PrepareAsync() && !stopping)
            {
                updateReadyAt = Environment.TickCount64;
                installTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                installTimer.Tick += (_, _) => InstallWhenQuiet();
                installTimer.Start();
            }
        }
        // İlk denetim gövde kurulmadan önce Açılış denetiminde yapıldı.
        updateTimer = new DispatcherTimer { Interval = AutoUpdate.CheckEvery };
        updateTimer.Tick += (_, _) => Check();
        updateTimer.Start();
    }

    /// <summary>Bu sürümün sessiz kurulumu denendi, olmadı: artık kullanıcıya gösterilir.</summary>
    public bool UpdateNeedsClick => Updater.Available is { } u && Settings.UpdateAttemptVersion == u.Version && !Updater.Busy;

    long? updateReadyAt;
    DispatcherTimer? installTimer;

    /// <summary>Paket hazır: kullanıcı bir işin ortasında değilse sessizce kur ve yeniden aç.</summary>
    async void InstallWhenQuiet()
    {
        if (stopping || Updater.Busy || updateReadyAt is not { } since || Updater.Available is not { } update) return;
        var busy = dialog is not null || openingPaydaForm || Service.Busy || translator.Busy || translator.OverlayOpen
            || Repeater.Shared.IsRepeating || VideoProcess.AnyRunning || main is { IsActive: true };
        if (!AutoUpdate.MayInstall(TimeSpan.FromMilliseconds(Environment.TickCount64 - since), Native.IdleTime(), busy)) return;
        if (!Settings.BeginUpdateAttempt(update.Version, openAfter: main is { IsVisible: true }) || await Updater.InstallAsync(Exit) is not null)
        {
            // Deneme hakkı bitti ya da indirme/başlatma olmadı: bir sonraki turda baştan denetlenir (düzeltilmiş yeni sürüm çıkmış olabilir).
            installTimer?.Stop();
            updateReadyAt = null;
        }
    }

    public async void InstallUpdate()
    {
        if (await Updater.InstallAsync(Exit) is { } problem)
            System.Windows.MessageBox.Show(problem, "Gözcü — güncelleme", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void CreateTray()
    {
        using var stream = typeof(Shell).Assembly.GetManifestResourceStream("gozcu.ico");
        tray = new WinForms.NotifyIcon
        {
            Icon = stream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(stream, new System.Drawing.Size(16, 16)),
            Text = "Gözcü",
            Visible = true,
        };
        var menu = new WinForms.ContextMenuStrip();
        var updateItem = new WinForms.ToolStripMenuItem("Güncelle") { Visible = false, Font = new System.Drawing.Font(WinForms.Control.DefaultFont, System.Drawing.FontStyle.Bold) };
        updateItem.Click += (_, _) => InstallUpdate();
        menu.Items.Add(updateItem);
        menu.Items.Add("Gözcü’yü aç", null, (_, _) => ShowMain());
        var cardItem = new WinForms.ToolStripMenuItem("Müşteri kartı") { CheckOnClick = true, Checked = Settings.ShowCustomerCard };
        cardItem.CheckedChanged += (_, _) => { Settings.ShowCustomerCard = cardItem.Checked; Settings.Save(); if (cardItem.Checked) hiddenFor = null; UpdateCard(); };
        menu.Items.Add(cardItem);
        menu.Items.Add("Müşteri kartını sağ üst köşeye al", null, (_, _) => ResetCardPlace());
        var expandItem = new WinForms.ToolStripMenuItem("Hazır Yanıtlar (kısayollar)") { CheckOnClick = true, Checked = Replies.Library.ExpansionEnabled };
        expandItem.CheckedChanged += (_, _) => { Replies.Library.ExpansionEnabled = expandItem.Checked; Replies.Save(); };
        menu.Items.Add(expandItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        // Ekran Çeviri (Mac'te ToolHub menüsündeki gibi): bölge seç, yazdığını çevir, ekrandaki çeviriyi kapat.
        var regionItem = new WinForms.ToolStripMenuItem("Ekranı çevir (bölge seç)");
        regionItem.Click += (_, _) => RunTranslator(() => translator.TranslateRegion(trayTarget));
        menu.Items.Add(regionItem);
        var typedItem = new WinForms.ToolStripMenuItem("Yazdığımı çevir");
        typedItem.Click += (_, _) => RunTranslator(async () =>
        {
            if (trayTarget != IntPtr.Zero) { Native.SetForegroundWindow(trayTarget); await Task.Delay(250); }
            translator.TranslateTyped();
        });
        menu.Items.Add(typedItem);
        var closeTranslationItem = new WinForms.ToolStripMenuItem("Ekrandaki çeviriyi kapat") { Visible = false };
        closeTranslationItem.Click += (_, _) => translator.CloseOverlay();
        menu.Items.Add(closeTranslationItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        var startItem = new WinForms.ToolStripMenuItem("Oturum açılınca başlat") { CheckOnClick = true, Checked = Autostart.IsEnabled };
        startItem.CheckedChanged += (_, _) => { try { Autostart.Set(startItem.Checked); } catch (Exception e) { Log.Write("başlangıç: " + e.Message); } };
        menu.Items.Add(startItem);
        menu.Items.Add("Güncellemeleri denetle", null, async (_, _) =>
        {
            var result = await Updater.CheckAsync();
            Balloon("Gözcü", Updater.Available is { } u ? $"Gözcü {u.Version} hazır — güncellemek için tıkla." : result, update: Updater.Available is not null);
        });
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => Exit());
        menu.Opening += (_, _) =>
        {
            updateItem.Visible = Updater.Available is not null;
            updateItem.Text = Updater.Busy ? "Güncelleniyor…" : $"Gözcü {Updater.Available?.Version} sürümüne güncelle";
            cardItem.Checked = Settings.ShowCustomerCard;
            expandItem.Checked = Replies.Library.ExpansionEnabled;
            startItem.Checked = Autostart.IsEnabled;
            trayTarget = EkranCeviriServisi.WindowBehindGozcu();
            closeTranslationItem.Visible = translator.OverlayOpen;
            regionItem.Enabled = !translator.Busy;
            typedItem.Enabled = !translator.Busy;
            typedItem.Text = translator.Settings.KisayolAcik ? $"Yazdığımı çevir ({translator.HotkeyText})" : "Yazdığımı çevir";
        };
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) ShowMain(); };
        tray.BalloonTipClicked += (_, _) =>
        {
            if (balloonIsUpdate && Updater.Available is not null) { InstallUpdate(); return; }
            ShowMain(); main?.ShowPage(balloonPage);
        };
    }

    /// <summary>Tepsi menüsünden Ekran Çeviri eylemi: menü kapanınca çalışır, hata Gözcü'yü düşürmez.</summary>
    void RunTranslator(Action action) => RunTranslator(() => { action(); return Task.CompletedTask; });

    void RunTranslator(Func<Task> action) => ui.BeginInvoke(async () =>
    {
        try { await action(); }
        catch (Exception e) { Log.Write("ekran çeviri (tepsi): " + e.GetType().Name); Balloon("Ekran Çeviri", "Çeviri başlatılamadı: " + e.Message, page: "Ekran Çeviri"); }
    });

    public void ShowMain()
    {
        main ??= new MainWindow(Service, Replies, this);
        main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
    }

    // ---------- Sohbet izleyici ----------

    /// <summary>Öndeki pencere sohbet uygulaması mı (Payda'ya bakma sıklığı buna göre).</summary>
    volatile bool chatInFront;

    void StartWatcher()
    {
        ChatIdentity? lastRead = null, delivered = null;
        var emptyReads = 0;
        var loop = new ChatWatchLoop((foreground, refresh) =>
        {
            var revision = ChatSignals.Revision;
            var chat = ChatReader.Read(foreground, refreshHeader: refresh);
            var unchanged = !refresh && chat?.SameChat(lastRead) == true;
            lastRead = chat;
            chatInFront = chat is not null;
            Raporlayici.PaydaOkuma(chat, foreground);
            // Titremesizlik: aynı pencerede numara okunmuşken TEK okumalık boşluk (WhatsApp'ın anlık yeniden çizimi)
            // kartı "numara okunamadı"ya düşürmez; boşluk art arda 3 okuma (~0,5 sn) sürerse kabul edilir.
            var known = Volatile.Read(ref delivered);
            if (chat is { Phone: null, ChatName: null } && known is { Phone: not null } && known.Hwnd == chat.Hwnd && ++emptyReads < 3)
                chat = null;
            else if (chat is not null && (chat.Phone is not null || chat.ChatName is not null)) emptyReads = 0;
            var headerKnown = chat is not null && (chat.Phone is not null || chat.ChatName is not null);
            // Sohbetten çıkınca son kart görünmeye devam eder.
            if (chat is not null && !chat.SameChat(Volatile.Read(ref delivered)))
                ui.BeginInvoke(() =>
                {
                    if (stopping || ChatSignals.Revision != revision || Native.GetForegroundWindow() != foreground) return;
                    Volatile.Write(ref delivered, chat);
                    SeenWindows[chat.MapKey] = chat.AccountKey.Length > 0 ? $"{chat.AppName} · {chat.AccountKey}" : chat.AppName;
                    Service.OnChat(chat);
                });
            return (lastRead is not null, headerKnown, unchanged);
        }, () => stopping);
        watcher = new Thread(loop.Run) { IsBackground = true, Name = "Gözcü sohbet izleyici" };
        watcher.SetApartmentState(ApartmentState.MTA);
        watcher.Start();
    }

    /// <summary>× ile gizlenen sohbet: aynı sohbette kart gizli kalır, başka sohbet açılınca yine görünür.</summary>
    string? hiddenFor;

    static string? ConversationKey(ChatIdentity? chat) => chat is null ? null : chat.Phone ?? $"{chat.MapKey}|{chat.ChatName ?? chat.WindowTitle}";

    public void UpdateCard()
    {
        var key = ConversationKey(Service.CurrentChat);
        if (hiddenFor is not null && key is not null && key != hiddenFor) hiddenFor = null;
        var show = Settings.ShowCustomerCard && Service.IsReady && key is not null && key != hiddenFor;
        if (!show) { if (card.IsVisible) card.Hide(); return; }
        if (!card.IsVisible)
        {
            card.Show();
            card.Place();
        }
    }

    void HideCard()
    {
        hiddenFor = ConversationKey(Service.CurrentChat);
        UpdateCard();
    }

    /// <summary>Kartı varsayılan yere (sağ üst köşe) alır.</summary>
    public void ResetCardPlace()
    {
        Settings.CardPlacement = null;
        Settings.Save();
        card.Placement = CardPlacement.Standard;
        hiddenFor = null;
        UpdateCard();
        card.Place();
    }

    // ---------- Pencereler ----------

    async Task OpenPaydaFormAsync(string? requestCode = null)
    {
        if (openingPaydaForm || stopping) return;
        openingPaydaForm = true;
        try
        {
            var chat = Service.CurrentChat;
            var project = Service.Settings.ProjectId;
            var revision = ChatSignals.Revision;
            string? suggestion = null;
            if (chat is { Phone: null } && ChatReader.CaptureRegion(chat.Hwnd) is { } region
                && Native.GetForegroundWindow() == chat.Hwnd)
            {
                suggestion = await HeaderOcr.SuggestAsync(chat.Hwnd, region, () => !stopping && ChatSignals.Revision == revision);
                if (stopping || ChatSignals.Revision != revision || Native.GetForegroundWindow() != chat.Hwnd
                    || !ReferenceEquals(chat, Service.CurrentChat) || project != Service.Settings.ProjectId) return;
            }
            var form = new FormContent(Service, CloseDialog, ocrSuggestion: suggestion);
            if (requestCode is not null) form.SelectQuick(requestCode);
            OpenDialog("Payda — kayıt", form, 760);
        }
        finally { openingPaydaForm = false; }
    }

    void OpenDialog(string title, UIElement content, double width)
    {
        var foreground = Native.GetForegroundWindow();
        if (Native.ProcessId(foreground) != (uint)Environment.ProcessId) returnTo = foreground;
        dialog?.Close();
        dialog = Ui.Dialog(title, content, width);
        dialog.Closed += (_, _) => dialog = null;
        dialog.Show();
        dialog.Activate();
    }

    void CloseDialog()
    {
        dialog?.Close();
        dialog = null;
        if (returnTo != IntPtr.Zero && Native.IsWindow(returnTo)) Native.SetForegroundWindow(returnTo);
    }

    public void OpenVoice() => OpenDialog("Sesli mesaj", VoiceContent.Build(Service, CloseDialog), 520);

    public void Exit()
    {
        Exiting = true;
        Dispose();
        app.Shutdown();
    }

    public void Dispose()
    {
        if (stopping) return;
        stopping = true;
        Repeater.Shared.Dispose();
        VideoProcess.KillAll();
        overlay.Stop();
        ChatSignals.Uninstall();
        updateTimer?.Stop();
        ferdium.Dispose();
        installTimer?.Stop();
        sentences.Dispose();
        translator.Dispose();
        Service.Stop();
        keyboard.Dispose();
        InputHooks.Shared.Stop();
        if (tray is not null) { tray.Visible = false; tray.Dispose(); tray = null; }
        Log.Write("Gözcü kapandı");
        Raporlayici.Durdur();
    }
}

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == AccessAdmin.Flag) return AccessAdmin.Run(args);
        if (args.Length > 0 && args[0] == ChildProcessJob.ProofFlag) return ChildProcessJob.ProofChild();
        if (args.Length > 0 && args[0] == "--self-test") return SelfTest.Run(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "gozcu-sinama"));
        if (args.Length > 1 && args[0] == "--rapor-dene") return Raporlayici.Dene(args[1], args.Length > 2 ? args[2] : null);
        using var mutex = new Mutex(true, @"Local\Gozcu.TekKopya", out var first);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Gozcu.Goster");
        if (!first && args.Contains("--wait-for-instance"))
        {
            try { first = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first)
        {
            if (!args.Contains("--tray")) showSignal.Set();   // ikinci açılış: var olan pencereyi öne getir
            return 0;
        }
        // Hata raporları açılıştan itibaren (açılış hataları da gelsin); kabuk açılınca canlı ayar nesnesine bağlanır.
        Raporlayici.Ayar = AppSettings.Load();
        Raporlayici.Baslat();
        var app = CreateApplication();
        app.DispatcherUnhandledException += (_, e) => { Log.Write("beklenmeyen hata: " + e.Exception); Raporlayici.Cokme(e.Exception, olumcul: false); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Write("beklenmeyen hata (iş parçacığı): " + e.ExceptionObject);
            Raporlayici.Cokme(e.ExceptionObject, olumcul: e.IsTerminating);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("gözlenmeyen görev hatası: " + e.Exception); Raporlayici.Cokme(e.Exception, olumcul: false); e.SetObserved(); };
        using var stopListener = new ManualResetEvent(false);
        Shell? shell = null;
        StartupGate? gate = null;
        Thread? listener = null;
        var startHidden = args.Contains("--tray");
        app.Startup += (_, _) =>
        {
            var updater = new Updater();
            gate = new StartupGate(updater, () =>
            {
                gate = null;
                try { shell = new Shell(app, startHidden, updater); }
                catch (Exception ex)
                {
                    // Görünmez ama kancaları kurulu bir süreç kalmasın (ikinci açılış da bir şey yapamazdı): kaydet, söyle, kapan.
                    Log.Write("açılış hatası: " + ex);
                    System.Windows.MessageBox.Show("Gözcü açılırken bir hata oluştu ve kapanacak.\n\n" + ex.Message, "Gözcü",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    app.Shutdown(1);
                }
            }, autoInstall: version => AppSettings.Load().BeginUpdateAttempt(version, openAfter: !startHidden), quiet: startHidden);
            listener = new Thread(() =>
            {
                WaitHandle[] signals = [stopListener, showSignal];
                while (WaitHandle.WaitAny(signals) == 1)
                    app.Dispatcher.BeginInvoke(() =>
                    {
                        startHidden = false;
                        if (shell is not null) shell.ShowMain();
                        else gate?.Present();
                    });
            }) { IsBackground = true };
            listener.Start();
            _ = gate.VerifyAsync();
        };
        app.Exit += (_, _) => shell?.Dispose();
        try { return app.Run(); }
        finally
        {
            stopListener.Set();
            listener?.Join();
            mutex.ReleaseMutex();
        }
    }

    public static Application CreateApplication()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // Sahip: Mac'teki gibi aynı görüntü → Fluent KOYU tema (Mac Gözcü koyu görünümde); renkler Ui'de Mac renkleri.
        app.ThemeMode = ThemeMode.Dark;
        try
        {
            app.Resources["GozcuIcon"] = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/gozcu-256.png", UriKind.Absolute));
        }
        catch { }
        return app;
    }
}
