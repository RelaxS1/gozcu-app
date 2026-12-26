using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Gozcu.Core;

namespace Gozcu.App;

public enum CustomerState { Idle, Loading, NotFound, Failed, Found }

/// <summary>
/// Gözcü ↔ Payda köprüsü (Mac'teki PaydaBridge'in Windows karşılığı). Okuma Firestore REST, yazma yalnız Payda
/// callable'ları ve YALNIZ kullanıcı bir düğmeye basınca. Ekranlar <see cref="Changed"/> ile tazelenir.
/// </summary>
public sealed class PaydaService
{
    public AppSettings Settings { get; }
    public PaydaClient Client { get; private set; }
    readonly Dispatcher ui;
    readonly bool persists;
    readonly bool offline;
    readonly ChatContextTracker tracker = new();
    readonly Dictionary<string, (PaydaCustomer? Card, DateTime At)> cache = new();
    readonly HashSet<string> inFlight = new();
    UnfilledChats unfilled;
    DispatcherTimer? syncTimer;
    DispatcherTimer? suggestionTimer;
    string? customerCursor;
    DateTime lastReminderFetch = DateTime.MinValue, lastSnippetFetch = DateTime.MinValue;
    DateTime lastConfigFetch = DateTime.MinValue, lastProjectsFetch = DateTime.MinValue, lastOnDemand = DateTime.MinValue;
    string lastConfigError = "";
    /// <summary>Sohbet uygulaması ya da Gözcü önde mi (Shell verir): öndeyken Payda'ya 20 sn'de bir, değilken 2 dk'da bir bakılır.</summary>
    public Func<bool> InUse { get; set; } = () => true;
    bool syncing, syncAgain, syncAgainFull;

    public event Action? Changed;
    public event Action? ChatChanged;
    /// <summary>Payda'daki ortak hazır metinler değişti (ya da ilk kez geldi).</summary>
    public event Action? SnippetsChanged;
    /// <summary>Liste işaretlerinden biri değişti (yeni durum geldi).</summary>
    public event Action? ListChanged;

    /// <summary>Sohbet listesindeki bir numaranın Payda durumu (2 dk taze sayılır).</summary>
    public sealed record ListEntry(PaydaListStatus Status, double? LastRecordMs, DateTime FetchedAt);
    readonly Dictionary<string, ListEntry> listEntries = new();
    readonly HashSet<string> listInFlight = new();
    readonly Dictionary<string, long> listRetryAt = new();
    int projectRevision;
    int customerRevision;

    /// <summary>
    /// Görünen satırların numaraları için eksik/eskimiş durumları arka planda getirir (en çok 4 aynı anda; Mac ile aynı).
    /// Arayüz iş parçacığından çağrılır.
    /// </summary>
    public void RequestListStatuses(IEnumerable<string> phones)
    {
        if (offline || !IsReady || Settings.ProjectId is not { } pid) return;
        var ticks = Environment.TickCount64;
        var now = DateTime.Now;
        var stale = phones.Select(PaydaPhone.Canonical).Where(key => key.Length > 0 && !listInFlight.Contains(key)
            && ticks >= listRetryAt.GetValueOrDefault(key)
            && (!listEntries.TryGetValue(key, out var e) || now - e.FetchedAt > TimeSpan.FromMinutes(2))).Distinct()
            .Take(Math.Max(0, 4 - listInFlight.Count)).ToList();
        var revision = projectRevision;
        var client = Client;
        var threshold = RiskThreshold;
        foreach (var key in stale)
        {
            listInFlight.Add(key);
            _ = RefreshListStatus(client, pid, key, threshold, revision);
        }
    }

    async Task RefreshListStatus(PaydaClient client, string pid, string key, int threshold, int revision)
    {
        PaydaCustomer? card = null;
        var ok = true;
        try { card = await client.CustomerAsync(pid, key).ConfigureAwait(false); }
        catch { ok = false; }
        if (ui.HasShutdownStarted) return;
        await ui.InvokeAsync(() =>
        {
            if (projectRevision != revision) return;
            listInFlight.Remove(key);
            if (!ok)
            {
                var now = Environment.TickCount64;
                if (listRetryAt.Count >= 512)
                {
                    foreach (var expired in listRetryAt.OrderBy(e => e.Value).Take(64).Select(e => e.Key).ToArray())
                        listRetryAt.Remove(expired);
                }
                listRetryAt[key] = now + 8000;
                return;
            }
            listRetryAt.Remove(key);
            // HIZ: liste işareti için çekilen kart, müşteri kartı önbelleğine de girer — o sohbete tıklayınca kart ağ
            // beklemeden ANINDA açılır (eskiden aynı kart ikinci kez isteniyordu).
            PutCache(key, card);
            StoreListEntry(key, card, threshold);
            ListChanged?.Invoke();
        });
    }

    void StoreListEntry(string key, PaydaCustomer? card, int threshold)
    {
        var status = card?.Status(threshold) ?? PaydaListStatus.Classify(false, 0, 0, [], false, false, threshold);
        var last = card is null ? (double?)null : card.Purchases.Select(p => p.AtMs).Concat(card.Touches.Select(t => t.AtMs)).DefaultIfEmpty().Max();
        listEntries[key] = new ListEntry(status, last is 0 ? null : last, DateTime.Now);
        if (listEntries.Count > 512)
            foreach (var expired in listEntries.OrderBy(e => e.Value.FetchedAt).Take(64).Select(e => e.Key).ToArray())
                listEntries.Remove(expired);
    }

    void PutCache(string key, PaydaCustomer? card)
    {
        cache[key] = (card, DateTime.Now);
        if (cache.Count > 1024)
            foreach (var expired in cache.OrderBy(e => e.Value.At).Take(128).Select(e => e.Key).ToArray())
                cache.Remove(expired);
    }

    public void SetListBadgesEnabled(bool value)
    {
        Settings.ShowListBadges = value;
        Save();
        Raise();
    }

    /// <summary>Listedeki satır Payda'da kim? Telegram satırında numara yazmaz: kullanıcı adı ya da daha önce kaydedilen anahtar kullanılır.</summary>
    public ChatListPerson ListPerson(ChatListRow row) =>
        ChatListPerson.Resolve(row.Phone, row.NameKey is { } key ? Settings.NameToPhone.GetValueOrDefault(key) : null, row.Checked);

    public ListEntry? ListEntryFor(string phone) => listEntries.TryGetValue(PaydaPhone.Canonical(phone), out var e) ? e : null;

    /// <summary>Yalnız sınama/önizleme: ağsız liste durumu.</summary>
    public void SetListEntryForPreview(string phone, PaydaListStatus status, double? lastRecordMs) =>
        listEntries[PaydaPhone.Canonical(phone)] = new ListEntry(status, lastRecordMs, DateTime.Now);
    /// <summary>Bildirim: başlık, metin, hatırlatma kimliği (varsa).</summary>
    public Action<string, string, string?>? Notify { get; set; }

    public List<(string Id, string Name)> Projects { get; private set; } = [];
    public PaydaProjectConfig? Config { get; private set; }
    public int RiskThreshold { get; private set; } = 4;
    public ChatIdentity? CurrentChat { get; private set; }
    public CustomerState CustomerState { get; private set; }
    public PaydaCustomer? Customer { get; private set; }
    public string CustomerError { get; private set; } = "";
    public List<PaydaSnippet> Snippets { get; private set; } = [];
    public bool SnippetsAllowed { get; private set; } = true;
    public List<PaydaSnippet> Suggestions { get; private set; } = [];
    public List<PaydaReminder> Reminders { get; private set; } = [];
    public List<string> UnfilledPhones { get; private set; } = [];
    public List<string>? VoiceAliases { get; private set; }
    public string VoiceStatus { get; private set; } = "";
    public string Message { get; set; } = "";
    public bool Busy { get; private set; }
    public Dictionary<string, double>? Rates { get; private set; }
    DateTime ratesAt = DateTime.MinValue;
    public DateTime? LastLiveRefresh { get; private set; }

    public bool IsSignedIn => Client.Uid is not null;
    public bool IsReady => IsSignedIn && Config is not null;
    public IEnumerable<PaydaReminder> CurrentReminders => Reminders.Where(r => r.BelongsTo(CurrentChat?.Phone));
    /// <summary>Aldı (satış) formundaki türler — Payda'nın kendi listesi (Gözcü ayrı liste tutmaz; sahip 2026-12-07).</summary>
    public List<string> SaleOptions => PaydaCategories.SaleOptions(Config?.SaleCategories ?? []);
    /// <summary>Almadı (görüşme) "Ne istedi?" seçenekleri — yine Payda'nın listesi; önce cam/buluşma talepleri.</summary>
    public List<TouchOption> TouchOptions => PaydaCategories.TouchOptions(Config?.SaleCategories ?? []);

    public PaydaService(AppSettings settings, Dispatcher ui, ISessionStore store, bool persists = true, HttpMessageHandler? handler = null)
    {
        Settings = settings;
        this.ui = ui;
        this.persists = persists;
        // Önizleme/sınama hizmeti (kalıcı değil, sahte sunucu da yok) hiçbir zaman ağa çıkmasın: liste durumu yalnız elle verilir.
        offline = !persists && handler is null;
        Client = new PaydaClient(settings.PaydaEnvironment, store, handler);
        unfilled = persists ? LoadUnfilled() : new UnfilledChats();
    }

    void Raise() => Changed?.Invoke();
    void Save() { if (persists) Settings.Save(); }

    // ---------- Başlangıç / giriş ----------

    public void Start()
    {
        syncTimer = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.Background, async (_, _) => await SyncNowAsync(false), ui);
        syncTimer.Start();
        if (!offline) _ = Client.WarmUpAsync();
        if (IsSignedIn) _ = LoadProjectsAsync();
    }

    public void Stop() => syncTimer?.Stop();

    public async Task<bool> SignInAsync(string email, string password)
    {
        Busy = true; Message = ""; Raise();
        try
        {
            await Client.SignInAsync(email.Trim(), password);
            Log.Write("Payda girişi yapıldı");
            await LoadProjectsAsync();
            return true;
        }
        catch (Exception e) { Message = e.Message; return false; }
        finally { Busy = false; Raise(); }
    }

    public void SignOut()
    {
        Client.SignOut();
        ResetProjectData();
        Projects = [];
        Config = null;
        Raise();
    }

    public void SetEnvironment(PaydaEnvironment environment, ISessionStore store)
    {
        Settings.Environment = environment == PaydaEnvironment.Emulator ? "emulator" : "live";
        Settings.ProjectId = null;
        Save();
        Client = new PaydaClient(environment, store);
        ResetProjectData();
        Projects = [];
        Config = null;
        Raise();
    }

    public async Task LoadProjectsAsync()
    {
        try
        {
            var client = Client;
            var projects = await client.ProjectsAsync();
            if (Client != client || !IsSignedIn) return;
            Projects = projects;
            lastProjectsFetch = DateTime.Now;
            var selectedId = Settings.ProjectId;
            if (selectedId is null || Projects.All(p => p.Id != selectedId))
                selectedId = Projects.Count == 1 ? Projects[0].Id : null;
            if (selectedId != Settings.ProjectId)
            {
                Config = null;
                ResetProjectData();
                Settings.ProjectId = selectedId;
                Save();
            }
            Message = Projects.Count == 0 ? "Bu Payda hesabına atanmış proje bulunamadı." : "";
            if (selectedId is not null) await LoadConfigAsync();
        }
        catch (Exception e) { Message = e.Message; }
        Raise();
    }

    public async Task SelectProjectAsync(string pid)
    {
        Settings.ProjectId = pid;
        Config = null;
        Save();
        ResetProjectData();
        await LoadConfigAsync();
    }

    async Task LoadConfigAsync()
    {
        if (Settings.ProjectId is not { } pid) return;
        var client = Client;
        var revision = projectRevision;
        try
        {
            var (config, threshold) = await client.ProjectAsync(pid);
            if (revision != projectRevision || client != Client) return;
            Config = config;
            RiskThreshold = threshold;
            lastConfigFetch = DateTime.Now;
            Message = "";
            Log.Write("Payda projesi yüklendi");
            if (!offline) { _ = Client.WarmUpAsync(); _ = RefreshRatesAsync(); }
            await SyncNowAsync(true);
            ChatChanged?.Invoke();
            LoadCustomer(true);
        }
        catch (Exception e)
        {
            if (revision != projectRevision || client != Client) return;
            Message = "Payda projesi yüklenemedi: " + e.Message;
            Log.Write(Message);
        }
        Raise();
    }

    void ResetProjectData()
    {
        projectRevision++;
        listInFlight.Clear();
        listRetryAt.Clear();
        listEntries.Clear();
        ListChanged?.Invoke();
        cache.Clear();
        Snippets = [];
        Suggestions = [];
        Reminders = [];
        UnfilledPhones = [];
        VoiceAliases = null;
        customerCursor = null;
        Customer = null;
        CustomerState = CustomerState.Idle;
        lastReminderFetch = lastSnippetFetch = lastConfigFetch = DateTime.MinValue;
    }

    /// <summary>
    /// Payda'da SONRADAN eklenen hesap/banka/tür/fiyat listesi düğmeye basmadan gelir (Mac'teki refreshConfig). Müşteri
    /// kartını sıfırlamaz; ne değiştiyse ekranda yazar.
    /// </summary>
    public async Task RefreshConfigAsync()
    {
        if (Settings.ProjectId is not { } pid) return;
        var client = Client;
        var revision = projectRevision;
        try
        {
            var (config, threshold) = await client.ProjectAsync(pid);
            if (revision != projectRevision || client != Client) return;
            lastConfigFetch = DateTime.Now;
            lastConfigError = "";
            if (Config is { } old && PaydaChanges.Same(old, config) && threshold == RiskThreshold) return;
            // Boş yanıt (belge okunamadı/yok) eldeki çalışan ayarı silmesin.
            if (config.Accounts.Count == 0 && config.Banks.Count == 0 && Config is { Accounts.Count: > 0 }) return;
            if (Config is { } before && PaydaChanges.Message(PaydaChanges.Describe(before, config)) is { } text) Message = text;
            // İşaretler yeni eşikle yeniden hesaplansın.
            if (threshold != RiskThreshold) { listEntries.Clear(); ListChanged?.Invoke(); }
            Config = config;
            RiskThreshold = threshold;
            Log.Write($"Payda ayarları yenilendi: {config.Accounts.Count} hesap, {config.Banks.Count} banka");
            UpdateSuggestions();
            Raise();
        }
        catch (Exception e)
        {
            // 20 sn'de bir denenir: aynı hata günlüğe bir kez yazılır.
            if (e.Message == lastConfigError) return;
            lastConfigError = e.Message;
            Log.Write("Payda ayarları yenilenemedi: " + e.Message);
        }
    }

    /// <summary>Yeni katılınan / adı değişen projeler (seçili projeye dokunmaz).</summary>
    async Task RefreshProjectsAsync()
    {
        var client = Client;
        try
        {
            var projects = await client.ProjectsAsync();
            if (Client != client || !IsSignedIn) return;
            lastProjectsFetch = DateTime.Now;
            Projects = projects;
        }
        catch (Exception e) { Log.Write("projeler yenilenemedi: " + e.Message); lastProjectsFetch = DateTime.Now; }
    }

    // ---------- Sohbet ve müşteri kartı ----------

    public void OnChat(ChatIdentity? chat)
    {
        if (chat is { PeerId: not null, NameKey: { } peerKey, Phone: { } read })
        {
            // Telegram Web profili açıkken okunan kullanıcı adı kişi kimliğine bağlanır: profil kapalıyken de bilinir.
            var known = Settings.NameToPhone.GetValueOrDefault(peerKey);
            var next = ChatMemory.Learn(known, read, unique: true, typed: false);
            if (next != known) { Settings.NameToPhone[peerKey] = next; Save(); }
            var (value, fromMemory) = ChatMemory.Resolve(next, read);
            // Telegram uygulaması: bilgi sütunu kapanınca kişi yalnız görünen adıyla bilinir; ad benzersizse aynı kişiye götürür.
            if (chat.ChatName is { } shown && !ChatHeader.NotAName(shown) && value is not null && (chat with { PeerId = null }).NameKey is { } nameKey)
            {
                var before = Settings.NameToPhone.GetValueOrDefault(nameKey);
                var after = ChatMemory.Learn(before, value, unique: false, typed: false);
                if (after != before) { Settings.NameToPhone[nameKey] = after; Save(); }
            }
            chat = chat with { Phone = value, FromMemory = fromMemory };
        }
        else if (chat is not null && chat.Phone is null && RememberedPhone(Settings.NameToPhone, chat) is { } remembered)
            chat = chat with { Phone = remembered, FromMemory = true };
        if (chat?.SameChat(CurrentChat) == true || (chat is null && CurrentChat is null)) return;
        var phoneChanged = chat?.Phone != CurrentChat?.Phone;
        // Yeni mesajla pencere başlığı değişir ("(1) WhatsApp"): bu başka sohbet DEĞİL — açık ses metni, onay vb. korunur.
        var conversationChanged = chat?.ConversationKey != CurrentChat?.ConversationKey || chat?.MapKey != CurrentChat?.MapKey;
        CurrentChat = chat;
        if (phoneChanged) LoadCustomer(false);
        if (!conversationChanged) { Raise(); return; }
        UpdateSuggestions();
        ChatChanged?.Invoke();
        Raise();
    }

    /// <summary>
    /// Müşteri kartı. HIZ ve titremesizlik: önbellekte (liste işaretlerinden ya da önceki açılıştan) kart varsa ANINDA
    /// gösterilir; 60 sn'den eskiyse ya da <paramref name="force"/> ise arka planda tazelenir — kart boşalıp "yükleniyor"a
    /// düşmez. <paramref name="keepShown"/>: aynı kişide kayıt/canlı yenileme sonrası eldeki kart, yenisi gelene dek kalır.
    /// </summary>
    public void LoadCustomer(bool force, bool keepShown = false)
    {
        var request = ++customerRevision;
        var phone = CurrentChat?.Phone;
        if (phone is null || !IsReady || Settings.ProjectId is not { } pid)
        {
            CustomerState = CustomerState.Idle; Customer = null; Raise();
            return;
        }
        var key = PaydaPhone.Canonical(phone);
        if (cache.TryGetValue(key, out var hit) && DateTime.Now - hit.At < TimeSpan.FromMinutes(10))
        {
            Customer = hit.Card;
            CustomerState = hit.Card is null ? CustomerState.NotFound : CustomerState.Found;
            Raise();
            if (!force && DateTime.Now - hit.At < TimeSpan.FromSeconds(60)) return;
            _ = FetchCustomerAsync(pid, phone, key, request, projectRevision);
            return;
        }
        var showing = keepShown && Customer is not null && CustomerState == CustomerState.Found
            && PaydaPhone.Canonical(Customer.Phone) == key;
        if (!showing)
        {
            Customer = null;
            CustomerState = CustomerState.Loading;
            Raise();
        }
        _ = FetchCustomerAsync(pid, phone, key, request, projectRevision);
    }

    async Task FetchCustomerAsync(string pid, string phone, string key, int request, int project)
    {
        bool CurrentRequest() => request == customerRevision && project == projectRevision;
        try
        {
            var card = await Client.CustomerAsync(pid, phone);
            if (project != projectRevision) return;
            // Kart, liste işaretini de tazeler (kart ile liste hep aynı durumu gösterir).
            PutCache(key, card);
            StoreListEntry(key, card, RiskThreshold);
            ListChanged?.Invoke();
            if (!CurrentRequest()) return;
            Customer = card;
            CustomerState = card is null ? CustomerState.NotFound : CustomerState.Found;
        }
        catch (Exception e)
        {
            if (!CurrentRequest()) return;
            // Eldeki kart (önbellekten) varsa hata onu silmez; yalnız hiç kart yoksa hata gösterilir.
            if (Customer is null) { CustomerState = CustomerState.Failed; CustomerError = e.Message; }
            Log.Write("müşteri kartı okunamadı: " + e.GetType().Name);
        }
        Raise();
    }

    public string? AccountFor(ChatIdentity? chat)
    {
        if (chat is null || Config is null) return null;
        if (Settings.AccountMap.TryGetValue(chat.MapKey, out var mapped) && Config.Accounts.Contains(mapped)) return mapped;
        if (chat.AccountKey.Length > 0 && PaydaAccountMatch.Match(chat.AccountKey, Config.Accounts) is { } matched) return matched;
        return Config.Accounts.Count == 1 ? Config.Accounts[0] : null;
    }

    public string? AccountSource(ChatIdentity? chat)
    {
        if (chat is null || Config is null) return null;
        if (Settings.AccountMap.TryGetValue(chat.MapKey, out var mapped) && Config.Accounts.Contains(mapped))
            return chat.AccountKey.Length > 0 ? $"{chat.AppName} · {chat.AccountKey} eşlemesi" : $"{chat.AppName} eşlemesi";
        if (chat.AccountKey.Length > 0 && PaydaAccountMatch.Match(chat.AccountKey, Config.Accounts) is not null)
            return $"{chat.AppName} servisi “{chat.AccountKey}”";
        return Config.Accounts.Count == 1 ? "Projede tek hesap" : null;
    }

    public void MapAccount(string mapKey, string? account)
    {
        if (account is null) Settings.AccountMap.Remove(mapKey); else Settings.AccountMap[mapKey] = account;
        Save();
        Raise();
    }

    // ---------- İpuçları (yalnız kullanıcının kendi yazdıkları) ----------

    public void OnTyped(string text, IntPtr hwnd)
    {
        if (!Settings.CollectHints || CurrentChat is not { } chat || chat.Hwnd != hwnd) return;
        tracker.RecordTyped(text, chat.ConversationKey);
        if (chat.Phone is { } phone && text != "\b") NoteActivity(phone);
        ScheduleSuggestionUpdate();
    }

    public void OnReplyUsed(ReadyReply reply, IntPtr hwnd)
    {
        if (!Settings.CollectHints || CurrentChat is not { } chat || chat.Hwnd != hwnd) return;
        tracker.RecordReply(reply.DisplayTitle, reply.Content, chat.ConversationKey);
        if (chat.Phone is { } phone) NoteActivity(phone);
        ScheduleSuggestionUpdate();
    }

    void ScheduleSuggestionUpdate()
    {
        suggestionTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) =>
        {
            suggestionTimer!.Stop();
            UpdateSuggestions();
            Raise();
        }, ui);
        suggestionTimer.Stop();
        suggestionTimer.Start();
    }

    public void UpdateSuggestions()
    {
        var typed = CurrentChat is null ? "" : tracker.Context(CurrentChat.ConversationKey)?.TypedTail ?? "";
        Suggestions = Config is null ? [] : PaydaSnippetMatcher.Suggestions(Snippets, typed, Config.Banks);
    }

    /// <summary>Sınama ve önizleme: sohbete yazılmış gibi ipucu ekler.</summary>
    public void RecordTypedForPreview(string text, string? replyTitle = null, string? replyContent = null)
    {
        if (CurrentChat is null) return;
        if (replyTitle is not null) tracker.RecordReply(replyTitle, replyContent ?? "", CurrentChat.ConversationKey);
        tracker.RecordTyped(text, CurrentChat.ConversationKey);
        UpdateSuggestions();
    }

    public SaleDraft? MakeDraft()
    {
        if (Config is null) return null;
        var chat = CurrentChat;
        var account = AccountFor(chat);
        return SaleDraftBuilder.Build(chat?.Phone, chat is null ? null : tracker.Context(chat.ConversationKey), Config, account,
            account is not null && Settings.LastTone.TryGetValue(account, out var tone) ? tone : null);
    }

    public bool Copy(PaydaSnippet snippet)
    {
        if (!ClipboardSnapshot.TrySetText(snippet.Body)) { Message = "Pano meşgul; tekrar dene."; Raise(); return false; }
        Message = $"“{snippet.DisplayTitle}” panoda — sohbette Ctrl+V.";
        Raise();
        return true;
    }

    // ---------- Senkron (20 sn): metinler, hatırlatmalar, canlı yenileme, doldurulmadı ----------

    public async Task SyncNowAsync(bool full)
    {
        if (!IsReady || Settings.ProjectId is not { } pid) return;
        // Süren tur varken gelen istek kaybolmaz: tur bitince bir kez daha döner.
        if (syncing) { syncAgain = true; syncAgainFull |= full; return; }
        syncing = true;
        try
        {
            // Payda'daki yenilik (hesap, banka, tür, hazır not) düğmeye basmadan gelsin.
            var active = InUse();
            if (PaydaChanges.IsDue(lastConfigFetch, DateTime.Now, active)) await RefreshConfigAsync();
            if (full || PaydaChanges.IsDue(lastSnippetFetch, DateTime.Now, active)) await RefreshSnippetsAsync(pid);
            if (PaydaChanges.IsDue(lastProjectsFetch, DateTime.Now, false)) await RefreshProjectsAsync();
            if (full || DateTime.Now - lastReminderFetch > TimeSpan.FromSeconds(60)) await RefreshRemindersAsync(pid);
            if (Settings.LiveRefresh && (CurrentChat is not null || customerCursor is null)) await RefreshChangedCustomersAsync(pid);
            NotifyDueReminders();
            UpdateUnfilled();
        }
        finally { syncing = false; Raise(); }
        if (!syncAgain) return;
        var again = syncAgainFull;
        syncAgain = syncAgainFull = false;
        await SyncNowAsync(again);
    }

    /// <summary>
    /// Kullanıcı metinleri, formu ya da Payda sayfasını açtı: bekleme süresi dolmasa da Payda'ya hemen sorulur (en çok 5 sn'de bir).
    /// Eldeki içerik ekranda kalır, yenisi gelince yerine geçer.
    /// </summary>
    public void RefreshFromPayda()
    {
        if (offline || !IsReady || DateTime.Now - lastOnDemand < TimeSpan.FromSeconds(5)) return;
        lastOnDemand = DateTime.Now;
        lastSnippetFetch = lastConfigFetch = DateTime.Now.AddMinutes(-10);
        _ = SyncNowAsync(false);
    }

    async Task RefreshSnippetsAsync(string pid)
    {
        var client = Client;
        var revision = projectRevision;
        try
        {
            var list = await client.SnippetsAsync(pid);
            if (revision != projectRevision || client != Client) return;   // beklerken proje değiştirildi
            var first = lastSnippetFetch == DateTime.MinValue;
            lastSnippetFetch = DateTime.Now;
            SnippetsAllowed = list is not null;
            var fresh = list ?? [];
            if (!first && fresh.SequenceEqual(Snippets)) return;
            if (!first && PaydaChanges.Message(PaydaChanges.Describe(Snippets, fresh)) is { } text) Message = text;
            Snippets = fresh;
            UpdateSuggestions();
            SnippetsChanged?.Invoke();
        }
        catch (Exception e) { Log.Write("hazır metinler okunamadı: " + e.Message); }
    }

    public async Task RefreshChangedCustomersAsync(string pid)
    {
        try
        {
            var (ids, cursor) = await Client.ChangedCustomersAsync(pid, customerCursor);
            customerCursor = cursor;
            if (ids.Count == 0) return;
            foreach (var id in ids)
            {
                var changed = PaydaPhone.Canonical(id);
                cache.Remove(changed);
                listEntries.Remove(changed);
            }
            ListChanged?.Invoke();
            LastLiveRefresh = DateTime.Now;
            if (CurrentChat?.Phone is { } phone && ids.Any(id => PaydaPhone.LookupCandidates(phone).Contains(id))) LoadCustomer(true, keepShown: true);
        }
        catch (Exception e) { Log.Write("canlı yenileme: " + e.Message); }
    }

    async Task RefreshRemindersAsync(string pid)
    {
        try
        {
            Reminders = await Client.MyRemindersAsync(pid);
            lastReminderFetch = DateTime.Now;
        }
        catch (Exception e) { Log.Write("hatırlatmalar okunamadı: " + e.Message); }
    }

    public void NotifyDueReminders()
    {
        var notified = Settings.NotifiedReminders.ToHashSet();
        var changed = false;
        foreach (var reminder in ReminderPresets.DueNow(Reminders, DateTimeOffset.Now, notified))
        {
            changed = true;
            var who = string.Join(" · ", new[] { reminder.Account, reminder.Phone.Length > 0 ? "numara " + PaydaPhone.Mask(reminder.Phone) : "" }
                .Where(s => s.Length > 0));
            Notify?.Invoke("Payda hatırlatma", reminder.Note + (who.Length > 0 ? $" ({who})" : ""), reminder.Id);
            Settings.NotifiedReminders.Add(reminder.Id);
            Log.Write("hatırlatma bildirildi");
        }
        if (Settings.NotifiedReminders.Count > 300) { Settings.NotifiedReminders.RemoveRange(0, Settings.NotifiedReminders.Count - 300); changed = true; }
        if (changed) Save();
    }

    public async Task<bool> AddReminderAsync(DateTimeOffset due, string note)
    {
        if (Settings.ProjectId is not { } pid) { Message = "Önce Payda projesini seç."; Raise(); return false; }
        var text = note.Trim();
        var data = new JsonObject
        {
            ["pid"] = pid, ["op"] = "add", ["note"] = text.Length == 0 ? "Tekrar yaz" : (text.Length > 200 ? text[..200] : text),
            ["dueAtMs"] = due.ToUnixTimeMilliseconds(),
        };
        if (AccountFor(CurrentChat) is { } account) data["acc"] = account;
        if (CurrentChat?.Phone is { } phone) data["phone"] = phone;
        try
        {
            await Client.CallAsync("setReminder", data);
            Message = $"Hatırlatma eklendi: {due.LocalDateTime:d MMM HH:mm}. Bildirim yalnız sana gelir.";
            await RefreshRemindersAsync(pid);
            Raise();
            return true;
        }
        catch (Exception e) { Message = e.Message; Raise(); return false; }
    }

    public async Task CompleteReminderAsync(string id)
    {
        if (Settings.ProjectId is not { } pid) return;
        try
        {
            await Client.CallAsync("setReminder", new JsonObject { ["pid"] = pid, ["op"] = "done", ["id"] = id });
            Reminders = Reminders.Where(r => r.Id != id).ToList();
        }
        catch (Exception e) { Message = e.Message; }
        Raise();
    }

    // ---------- Doldurulmadı (yalnız bu bilgisayar, yalnız kullanıcı) ----------

    public void NoteActivity(string phone)
    {
        if (unfilled.Record(phone, DateTimeOffset.Now, TimeZoneInfo.Local)) { SaveUnfilled(); UpdateUnfilled(); }
    }

    public void UpdateUnfilled()
    {
        if (!IsReady || Settings.ProjectId is not { } pid) return;
        unfilled.Roll(DateTimeOffset.Now, TimeZoneInfo.Local);
        var unknown = new List<string>();
        UnfilledPhones = unfilled.Unfilled(DateTimeOffset.Now, TimeZoneInfo.Local, key =>
        {
            if (!cache.TryGetValue(key, out var hit) || DateTime.Now - hit.At > TimeSpan.FromMinutes(10)) { unknown.Add(key); return UnfilledChats.RecordState.Unknown; }
            return hit.Card?.LastRecordMs is { } ms ? UnfilledChats.RecordState.At(ms) : UnfilledChats.RecordState.None;
        });
        foreach (var key in unknown.Where(k => !inFlight.Contains(k)).Take(Math.Max(0, 4 - inFlight.Count)).ToList())
        {
            inFlight.Add(key);
            _ = Task.Run(async () =>
            {
                PaydaCustomer? card = null;
                var ok = true;
                try { card = await Client.CustomerAsync(pid, key); } catch { ok = false; }
                await ui.InvokeAsync(() =>
                {
                    inFlight.Remove(key);
                    if (ok) cache[key] = (card, DateTime.Now);
                    UpdateUnfilled();
                    Raise();
                });
            });
        }
        var minutes = Settings.EndOfDayMinutes;
        if (Settings.EndOfDay && UnfilledPhones.Count > 0 && unfilled.ShouldNotify(DateTimeOffset.Now, minutes / 60, minutes % 60, TimeZoneInfo.Local))
        {
            unfilled.NotifiedDay = UnfilledChats.DayKey(DateTimeOffset.Now, TimeZoneInfo.Local);
            SaveUnfilled();
            Notify?.Invoke("Payda’ya girilmedi", $"Bugün yazıştığın {UnfilledPhones.Count} sohbet Payda’da kayıtsız. Kart üstündeki mor sayıdan görebilirsin.", null);
        }
    }

    UnfilledChats LoadUnfilled()
    {
        try { if (File.Exists(AppPaths.Unfilled)) return JsonSerializer.Deserialize<UnfilledChats>(File.ReadAllText(AppPaths.Unfilled)) ?? new(); }
        catch { }
        return new UnfilledChats();
    }

    void SaveUnfilled()
    {
        if (!persists) return;
        try { Directory.CreateDirectory(AppPaths.Root); File.WriteAllText(AppPaths.Unfilled, JsonSerializer.Serialize(unfilled)); } catch { }
    }

    // ---------- Kayıt (Payda callable) ----------

    /// <summary>
    /// Ada kaydedilmiş numara (hesaba bağlı anahtarla). Gün/düğme yazısı ("Bugün", "Engelle") hiçbir zaman ad sayılmaz:
    /// eskiden bunlara kaydedilen numara her sohbete yapışıyordu. 3.4.1 öncesi hesapsız Ferdium kayıtlarına bakılmaz —
    /// o sürümlerin okuduğu "ad" çoğu zaman başlık düğmesinin yazısıydı (EFE: "…" düğmesine bağlı …27 her sohbete yapıştı).
    /// </summary>
    internal static string? RememberedPhone(IReadOnlyDictionary<string, string> map, ChatIdentity chat)
    {
        if (chat.PeerId is null && (chat.ChatName is not { } name || ChatHeader.NotAName(name))) return null;
        return chat.NameKey is { } key && map.TryGetValue(key, out var phone) && phone.Length > 0 ? phone : null;
    }

    void Remember(string phone)
    {
        if (phone.Length == 0 || CurrentChat is not { NameKey: { } key } chat || !(chat.Phone is null || chat.FromMemory || TelegramId.PeerOf(chat.Phone) is not null)) return;
        if (PaydaPhone.Canonical(phone) == PaydaPhone.Canonical(chat.Phone ?? "")) return;
        // Yalnız görünen ada bağlanacaksa ad gerçekten ad olmalı (gün/düğme yazısı değil).
        if (chat.PeerId is null && (chat.ChatName is not { } name || ChatHeader.NotAName(name))) return;
        var next = ChatMemory.Learn(Settings.NameToPhone.GetValueOrDefault(key), phone, unique: !chat.IsTelegram || chat.PeerId is not null, typed: true);
        if (Settings.NameToPhone.GetValueOrDefault(key) != next) { Settings.NameToPhone[key] = next; Save(); }
        CurrentChat = chat with { Phone = phone, FromMemory = next.Length > 0 };
    }

    void Invalidate(string phone)
    {
        var key = PaydaPhone.Canonical(phone);
        cache.Remove(key);
        listEntries.Remove(key);
        listRetryAt.Remove(key);
    }

    public async Task RefreshRatesAsync()
    {
        if (Rates is not null && DateTime.Now - ratesAt < TimeSpan.FromMinutes(15)) return;
        var fresh = await RateSource.FetchAsync();
        if (fresh is not null) { Rates = fresh; ratesAt = DateTime.Now; }
        else if (DateTime.Now - ratesAt >= TimeSpan.FromHours(1)) Rates = null;   // çok eski kurla satış gitmez
        Raise();
    }

    public async Task<bool> SubmitSaleAsync(string clientTxnId, string phone, string account, string bank, double amount, string currency,
        string category, string tone, string priceList, string note)
    {
        if (Settings.ProjectId is not { } pid) { Message = "Önce Payda projesini seç."; return false; }
        if (amount <= 0) { Message = "Tutar sıfırdan büyük olmalı."; return false; }
        Busy = true; Raise();
        try
        {
            var sale = new JsonObject
            {
                ["acc"] = account, ["amount"] = amount, ["cur"] = currency, ["name"] = $"{(category.Length == 0 ? "Satış" : category)} · {account}",
                ["platform"] = bank, ["customerPhone"] = phone, ["cat"] = category, ["tone"] = tone, ["note"] = note.Trim(),
                ["fiyatListesi"] = priceList,
            };
            if (currency != "TL")
            {
                await RefreshRatesAsync();
                if (Rates is null || !Rates.TryGetValue(currency, out var rate) || !Rates.TryGetValue("CHF", out var chf))
                {
                    Message = "Canlı kur alınamadı; döviz satışı gönderilmedi (Payda eksik kuru 1 TL sayardı). İnternet bağlantısını kontrol edip tekrar dene.";
                    return false;
                }
                sale["rateTry"] = rate;
                sale["chfTry"] = chf;
            }
            else if (Rates?.TryGetValue("CHF", out var chfTry) == true) sale["chfTry"] = chfTry;
            await Client.CallAsync("addTxn", new JsonObject { ["pid"] = pid, ["type"] = "sale", ["clientTxnId"] = clientTxnId, ["data"] = sale });
            Settings.LastTone[account] = tone;
            Save();
            Remember(phone);
            Invalidate(phone);
            if (CurrentChat is not null) tracker.Clear(CurrentChat.ConversationKey);
            Message = $"Satış Payda’ya kaydedildi: {SaleDraftBuilder.Format(amount)} {currency}, {account}.";
            LoadCustomer(true, keepShown: true);
            return true;
        }
        catch (Exception e) { Message = e.Message; return false; }
        finally { Busy = false; Raise(); }
    }

    /// <summary>Satın almayan görüşme (Payda logTouch). bank "yok" = görmedi.</summary>
    public async Task<bool> SubmitTouchAsync(string phone, string account, string wantCode, string want, string outcome, string bank, string priceList)
    {
        if (Settings.ProjectId is not { } pid) { Message = "Önce Payda projesini seç."; return false; }
        Busy = true; Raise();
        try
        {
            var bankSeen = bank.Length > 0 && bank != "yok";
            await Client.CallAsync("logTouch", new JsonObject
            {
                ["pid"] = pid, ["phone"] = phone, ["acc"] = account, ["wantKod"] = wantCode, ["want"] = want, ["outcome"] = outcome,
                ["bankSeen"] = bankSeen, ["bank"] = bankSeen ? bank : "", ["fiyatListesi"] = priceList,
            });
            Remember(phone);
            Invalidate(phone);
            if (CurrentChat is not null) tracker.Clear(CurrentChat.ConversationKey);
            Message = $"Görüşme Payda’ya kaydedildi ({account}).";
            LoadCustomer(true, keepShown: true);
            return true;
        }
        catch (Exception e) { Message = e.Message; return false; }
        finally { Busy = false; Raise(); }
    }

    /// <summary>
    /// Kartta tek dokunuş "Cam istiyor" (Payda'daki düğmenin karşılığı): banka Görmedi, liste Göstermedim, sonuç Almadı.
    /// Hesap eşlenmemişse kaydetmez (false; kart formu açar).
    /// </summary>
    public Task<bool> QuickCamAsync() => QuickTouchAsync("goruntulu", "Cam istiyor");

    /// <summary>Kartta tek dokunuş "Buluşma istiyor" (sahip: iç ayarları Cam istiyor ile aynı).</summary>
    public Task<bool> QuickMeetAsync() => QuickTouchAsync("bulusma", "Buluşma istiyor");

    /// <summary>Payda web'deki aynı düğmelerle aynı kayıt: talep kodu, "ne istiyor" metni, banka Görmedi, liste Göstermedim, Almadı.</summary>
    async Task<bool> QuickTouchAsync(string code, string title)
    {
        if (CurrentChat?.Phone is not { } phone) { Message = "Bu sohbette numara ya da kullanıcı adı okunamadı."; Raise(); return false; }
        if (AccountFor(CurrentChat) is not { } account) { Message = "Hesap eşlenmedi — formdan hesabı seç."; Raise(); return false; }
        var ok = await SubmitTouchAsync(PaydaPhone.Normalize(phone), account, code, PaydaCategories.QuickWant(code), "refused", "yok",
            PaydaProjectConfig.NotShown);
        if (ok) { Message = $"{title} kaydedildi ({account}) · hiçbir şey gösterilmedi · Almadı."; Raise(); }
        return ok;
    }

    /// <summary>Payda blockCustomer: numara TÜM hesaplarda engellenir; fraud ise "Dolandırıcı". Kaldırmayı Payda yalnız yönetici/ortağa açar.</summary>
    public async Task<bool> SetBlockAsync(string phone, bool block, bool fraud, string note)
    {
        if (Settings.ProjectId is not { } pid) { Message = "Önce Payda projesini seç."; return false; }
        Busy = true; Raise();
        try
        {
            var data = new JsonObject { ["pid"] = pid, ["phone"] = phone, ["op"] = block ? "block" : "unblock" };
            // Not "DOLANDIRICI · …" diye başlar: eski Payda "fraud" alanını bilmese de işaret notla taşınır.
            if (block) { data["fraud"] = fraud; data["note"] = fraud ? PaydaFraud.Note(note) : note.Trim(); }
            await Client.CallAsync("blockCustomer", data);
            Invalidate(phone);
            Message = block ? (fraud ? "Dolandırıcı olarak işaretlendi — tüm hesaplarda geçerli." : "Engellendi — tüm hesaplarda geçerli.") : "Engel kaldırıldı.";
            if (block && fraud && await Client.CustomerAsync(pid, phone) is { Fraud: false })
            {
                Message = "Bu müşteri zaten engelliydi; Payda’nın şu anki sürümü engelin üstüne “Dolandırıcı” yazamıyor. Yönetici engeli kaldırıp yeniden işaretlesin ya da Payda güncellensin.";
                LoadCustomer(true, keepShown: true);
                return false;
            }
            LoadCustomer(true, keepShown: true);
            return true;
        }
        catch (Exception e) { Message = e.Message; return false; }
        finally { Busy = false; Raise(); }
    }

    // ---------- Ses (Payda sesUret) ----------

    public async Task LoadVoicesAsync()
    {
        if (Settings.ProjectId is not { } pid) return;
        try
        {
            var result = await Client.CallAsync("sesDurum", new JsonObject { ["pid"] = pid }) as JsonObject;
            var open = (bool?)result?["acik"] ?? false;
            var aliases = (result?["takmaAdlar"] as JsonArray)?.Select(n => (string?)n).OfType<string>().ToList() ?? [];
            VoiceAliases = open ? aliases : [];
            VoiceStatus = !open ? "Payda’da ses anahtarı girilmemiş (Payda → Ayarlar → Ses)."
                : aliases.Count == 0 ? "Payda’da henüz ses tanımlı değil (Payda → Ayarlar → Ses)." : "";
        }
        catch (Exception e) { VoiceAliases = []; VoiceStatus = e.Message; }
        Raise();
    }

    public string? VoiceAlias(string? account) =>
        VoiceAliasPicker.Pick(account, VoiceAliases ?? [], account is not null && Settings.VoiceOverrides.TryGetValue(account, out var o) ? o : null);

    public void SetVoiceOverride(string account, string? alias)
    {
        if (alias is null) Settings.VoiceOverrides.Remove(account); else Settings.VoiceOverrides[account] = alias;
        Save();
        Raise();
    }

    /// <summary>Metni hesabın sesiyle seslendirir; dosya Müzik\Gözcü Ses'e yazılır. Metin günlüğe YAZILMAZ.</summary>
    public async Task<string?> GenerateVoiceAsync(string text, string alias, string account)
    {
        if (Settings.ProjectId is not { } pid) { VoiceStatus = "Önce Payda projesini seç."; Raise(); return null; }
        Busy = true; VoiceStatus = ""; Raise();
        try
        {
            // Duygu etiketleri Türkçe yazılır, Payda'ya İngilizcesi gider (Payda'nın kendi ekranıyla aynı).
            var result = await Client.CallAsync("sesUret", new JsonObject { ["pid"] = pid, ["takmaAd"] = alias, ["metin"] = PaydaVoiceTags.Translate(text) }, slow: true) as JsonObject;
            var base64 = (string?)result?["ses"];
            if (string.IsNullOrEmpty(base64)) { VoiceStatus = "Payda ses döndürmedi."; return null; }
            var bytes = Convert.FromBase64String(base64);
            Directory.CreateDirectory(AppPaths.VoiceFolder);
            var safe = string.Concat((account.Length == 0 ? "Ses" : account).Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            var path = Path.Combine(AppPaths.VoiceFolder, $"{safe} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.mp3");
            await File.WriteAllBytesAsync(path, bytes);
            Log.Write($"ses üretildi ({bytes.Length} bayt, {(int?)result?["karakter"] ?? 0} karakter)");
            return path;
        }
        catch (Exception e) { VoiceStatus = e.Message; return null; }
        finally { Busy = false; Raise(); }
    }

    // ---------- Önizleme ----------

    public void LoadPreview(PaydaProjectConfig config, ChatIdentity chat, PaydaCustomer? customer)
    {
        Config = config;
        CurrentChat = chat;
        Customer = customer;
        CustomerState = customer is null ? CustomerState.NotFound : CustomerState.Found;
        Snippets =
        [
            new("Bankalar", "Ziraat IBAN", "Ziraat Bankası · TR00 0000 0000 0000 0000 0000 00"),
            new("Bankalar", "Akbank IBAN", "Akbank · TR11 1111 1111 1111 1111 1111 11"),
            new("Fiyatlar", "Fiyat listesi 2026", "6 videos und 10 bilder 50.-\n12 videos 70.-"),
        ];
        Reminders = [new PaydaReminder("r1", "Tekrar yaz", DateTimeOffset.Now.AddDays(2).ToUnixTimeMilliseconds(), chat.Phone ?? "", "Mia", false)];
        UnfilledPhones = ["41760000001", "41760000002", "41760000003"];
        VoiceAliases = ["Sarah"];
        Rates = new() { ["CHF"] = 60.61, ["EUR"] = 55.56, ["USD"] = 50.76 };
        Raise();
    }
}

/// <summary>Canlı kur — Payda web istemcisiyle aynı kaynaklar (exchangerate-api, yedek frankfurter). Kur yoksa döviz satışı gitmez.</summary>
public static class RateSource
{
    static readonly string[] Currencies = ["CHF", "USD", "EUR"];
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    static bool Valid(Dictionary<string, double> rates) =>
        Currencies.All(c => rates.TryGetValue(c, out var v) && v > 0 && v <= 10_000 && double.IsFinite(v));

    public static async Task<Dictionary<string, double>?> FetchAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://api.exchangerate-api.com/v4/latest/TRY"));
            var rates = new Dictionary<string, double>();
            if (doc.RootElement.TryGetProperty("rates", out var table))
                foreach (var c in Currencies)
                    if (table.TryGetProperty(c, out var v) && v.GetDouble() > 0) rates[c] = 1 / v.GetDouble();
            if (Valid(rates)) return rates;
        }
        catch { }
        var fallback = new Dictionary<string, double>();
        foreach (var c in Currencies)
        {
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.frankfurter.dev/v1/latest?base={c}&symbols=TRY"));
                var value = doc.RootElement.GetProperty("rates").GetProperty("TRY").GetDouble();
                if (value > 0) fallback[c] = value;
            }
            catch { }
        }
        return Valid(fallback) ? fallback : null;
    }

    public static string Format(double value, int decimals) => value.ToString("N" + decimals, CultureInfo.GetCultureInfo("tr-TR"));
}
