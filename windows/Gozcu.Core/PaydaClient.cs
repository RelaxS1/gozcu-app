using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gozcu.Core;

/// <summary>Payda'ya nereden bağlanılacağı: canlı Firebase ya da yerel emülatör (test).</summary>
public enum PaydaEnvironment { Live, Emulator }

public static class PaydaEndpoints
{
    public const string Region = "europe-west1";
    /// <summary>Payda web istemcisindeki herkese açık Firebase web anahtarı (public/index.html).</summary>
    public const string ApiKey = "AIzaSyD-Ci0xZRa7FBMjXM7B05OvFDWM0Eiry5Y";

    public static string ProjectId(this PaydaEnvironment e) => e == PaydaEnvironment.Live ? "payda-platform" : "demo-payda";
    static string AuthBase(PaydaEnvironment e) => e == PaydaEnvironment.Live
        ? "https://identitytoolkit.googleapis.com/v1" : "http://127.0.0.1:9099/identitytoolkit.googleapis.com/v1";
    static string TokenBase(PaydaEnvironment e) => e == PaydaEnvironment.Live
        ? "https://securetoken.googleapis.com/v1" : "http://127.0.0.1:9099/securetoken.googleapis.com/v1";
    static string FirestoreBase(PaydaEnvironment e) =>
        (e == PaydaEnvironment.Live ? "https://firestore.googleapis.com/v1" : "http://127.0.0.1:8080/v1")
        + $"/projects/{e.ProjectId()}/databases/(default)/documents";

    public static Uri SignIn(this PaydaEnvironment e) => new($"{AuthBase(e)}/accounts:signInWithPassword?key={ApiKey}");
    public static Uri Refresh(this PaydaEnvironment e) => new($"{TokenBase(e)}/token?key={ApiKey}");
    public static Uri RunQuery(this PaydaEnvironment e, string? parent = null) =>
        new(FirestoreBase(e) + (parent is null ? "" : "/" + Encode(parent)) + ":runQuery");
    public static Uri Document(this PaydaEnvironment e, string path) => new(FirestoreBase(e) + "/" + Encode(path));
    public static Uri Callable(this PaydaEnvironment e, string name) => e == PaydaEnvironment.Live
        ? new($"https://{Region}-{e.ProjectId()}.cloudfunctions.net/{name}")
        : new($"http://127.0.0.1:5001/{e.ProjectId()}/{Region}/{name}");

    static string Encode(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
}

public class PaydaException(string message) : Exception(message);
public sealed class PaydaNotSignedIn() : PaydaException("Payda’ya giriş yapılmadı.");
public sealed class PaydaMissingEndpoint(string name) : PaydaException($"Bu Payda sürümünde “{name}” yok (Payda güncellenince açılır).");

/// <summary>Oturum (yenileme belirteci) nerede saklanır — Windows'ta DPAPI ile şifreli dosya.</summary>
public interface ISessionStore
{
    string? Load(string key);
    void Save(string key, string value);
    void Delete(string key);
}

public sealed class MemorySessionStore : ISessionStore
{
    readonly Dictionary<string, string> items = new();
    public string? Load(string key) => items.GetValueOrDefault(key);
    public void Save(string key, string value) => items[key] = value;
    public void Delete(string key) => items.Remove(key);
}

/// <summary>
/// Payda'nın REST uçlarıyla konuşan istemci. İstemci Firestore'a YAZMAZ (Payda kuralı): yazmalar Payda'nın kendi
/// yetki denetimli callable'larından (addTxn, logTouch, blockCustomer, setReminder, sesUret) geçer.
/// </summary>
public sealed class PaydaClient
{
    public sealed record Session(string Uid, string Email, string IdToken, string RefreshToken, DateTimeOffset ExpiresAt);

    public PaydaEnvironment Environment { get; }
    readonly HttpClient http;
    readonly HttpClient slowHttp;
    readonly ISessionStore store;
    readonly SemaphoreSlim tokenLock = new(1, 1);
    Session? session;

    public PaydaClient(PaydaEnvironment environment, ISessionStore store, HttpMessageHandler? handler = null)
    {
        Environment = environment;
        this.store = store;
        // HIZ: tek bağlantı havuzu (HTTP/2, uzun boşta kalma, canlı tutma). Varsayılanda 1 dk boşta kalan bağlantı kapanır
        // ve bir sonraki kart isteği yeni TLS el sıkışmasını (yüzlerce ms) bekler; liste işaretlerinin 4 eşzamanlı isteği de
        // aynı HTTP/2 bağlantısını paylaşır.
        var pooled = handler ?? new SocketsHttpHandler
        {
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(30),
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
            EnableMultipleHttp2Connections = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        http = new HttpClient(pooled, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(20),
            DefaultRequestVersion = System.Net.HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        slowHttp = new HttpClient(pooled, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(120),
            DefaultRequestVersion = System.Net.HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        var saved = store.Load(StoreKey);
        if (saved is not null)
        {
            try { session = JsonSerializer.Deserialize<Session>(saved); } catch { session = null; }
        }
    }

    string StoreKey => "payda-" + (Environment == PaydaEnvironment.Live ? "live" : "emulator");

    /// <summary>
    /// Bağlantıyı önceden ısıtır (DNS + TLS + HTTP/2): ilk müşteri kartı el sıkışmasını beklemesin. Veri göndermez, sonucu
    /// önemsizdir; hata sessizce yutulur.
    /// </summary>
    public Task WarmUpAsync() => Task.WhenAll(WarmAsync(Environment.Document("w")), WarmAsync(Environment.Callable("w")));

    async Task WarmAsync(Uri endpoint)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(endpoint.GetLeftPart(UriPartial.Authority)));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        }
        catch { }
    }
    public string? SignedInEmail => session?.Email;
    public string? Uid => session?.Uid;

    // ---------- Giriş ----------

    public async Task SignInAsync(string email, string password, CancellationToken ct = default)
    {
        var json = await PostJsonAsync(Environment.SignIn(), new JsonObject
        {
            ["email"] = email, ["password"] = password, ["returnSecureToken"] = true,
        }, ct);
        var idToken = (string?)json["idToken"];
        var refresh = (string?)json["refreshToken"];
        var uid = (string?)json["localId"];
        if (idToken is null || refresh is null || uid is null) throw new PaydaException(Message(json) ?? "Giriş yanıtı okunamadı.");
        var expires = double.TryParse((string?)json["expiresIn"], out var e) ? e : 3600;
        session = new Session(uid, (string?)json["email"] ?? email, idToken, refresh, DateTimeOffset.Now.AddSeconds(expires - 120));
        Persist();
    }

    public void SignOut()
    {
        session = null;
        store.Delete(StoreKey);
    }

    async Task<string> TokenAsync(CancellationToken ct)
    {
        await tokenLock.WaitAsync(ct);
        try
        {
            var current = session ?? throw new PaydaNotSignedIn();
            if (DateTimeOffset.Now < current.ExpiresAt) return current.IdToken;
            using var request = new HttpRequestMessage(HttpMethod.Post, Environment.Refresh())
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token", ["refresh_token"] = current.RefreshToken,
                }),
            };
            var json = await SendJsonAsync(request, http, ct);
            var idToken = (string?)json["id_token"];
            if (idToken is null)
            {
                var message = Message(json) ?? "";
                if (message.Contains("TOKEN_EXPIRED") || message.Contains("INVALID_REFRESH")) SignOut();
                throw new PaydaException(Message(json) ?? "Oturum yenilenemedi; yeniden giriş yap.");
            }
            var expires = double.TryParse((string?)json["expires_in"], out var e) ? e : 3600;
            session = current with
            {
                IdToken = idToken,
                RefreshToken = (string?)json["refresh_token"] ?? current.RefreshToken,
                ExpiresAt = DateTimeOffset.Now.AddSeconds(expires - 120),
            };
            Persist();
            return idToken;
        }
        finally { tokenLock.Release(); }
    }

    void Persist()
    {
        if (session is not null) store.Save(StoreKey, JsonSerializer.Serialize(session));
    }

    // ---------- Okuma ----------

    /// <summary>Kullanıcının üyesi olduğu projeler (Payda kuralı: memberUids içinde olan okur).</summary>
    public async Task<List<(string Id, string Name)>> ProjectsAsync(CancellationToken ct = default)
    {
        var uid = session?.Uid ?? throw new PaydaNotSignedIn();
        var query = new JsonObject
        {
            ["from"] = new JsonArray(new JsonObject { ["collectionId"] = "projects" }),
            ["where"] = FieldFilter("memberUids", "ARRAY_CONTAINS", new JsonObject { ["stringValue"] = uid }),
        };
        var rows = await RunQueryAsync(null, query, ct);
        return rows.Select(r => (r.Name.Split('/').Last(), FirestoreValue.Text(r.Fields.Get("name")) is { Length: > 0 } n ? n : "Proje")).ToList();
    }

    public async Task<(PaydaProjectConfig Config, int RiskThreshold)> ProjectAsync(string pid, CancellationToken ct = default)
    {
        var fields = await DocumentAsync($"projects/{pid}", ct) ?? new();
        // Payda'nın aynası (web work.saleCats/tones + sunucu txn.js): alan HİÇ YOKSA Payda'nın varsayılanı, boşsa boş.
        List<string> sale = fields.Get("saleCats") is null ? [.. PaydaProjectConfig.DefaultSaleCategories] : FirestoreValue.Names(fields.Get("saleCats"));
        List<string> tones = fields.Get("tones") is null ? [.. PaydaProjectConfig.DefaultTones] : FirestoreValue.Names(fields.Get("tones"));
        var config = new PaydaProjectConfig(pid, FirestoreValue.Text(fields.Get("name")) is { Length: > 0 } n ? n : "Proje",
            FirestoreValue.Names(fields.Get("accounts")), FirestoreValue.Names(fields.Get("banks")),
            sale, tones,
            FirestoreValue.Names(fields.Get("fiyatListeBasliklari")));
        var raw = fields.Get("musteriEngelEsik");
        var threshold = raw is null ? 4 : (int)FirestoreValue.Number(raw);
        return (config, threshold is >= 0 and <= 20 ? threshold : 4);
    }

    /// <summary>Müşteri kartı; numaranın farklı yazımlarını da dener. Kart yoksa null (yeni müşteri).</summary>
    public async Task<PaydaCustomer?> CustomerAsync(string pid, string phone, CancellationToken ct = default)
    {
        foreach (var candidate in PaydaPhone.LookupCandidates(phone))
        {
            var fields = await DocumentAsync($"projects/{pid}/customers/{candidate}", ct);
            if (fields is not null) return new PaydaCustomer(candidate, fields);
        }
        return null;
    }

    /// <summary>Ortak hazır metinler (shared/content.snippets). Okuma izni yoksa (pay ortağı) null.</summary>
    public async Task<List<PaydaSnippet>?> SnippetsAsync(string pid, CancellationToken ct = default)
    {
        Dictionary<string, object?> fields;
        try { fields = await DocumentAsync($"projects/{pid}/shared/content", ct) ?? new(); }
        catch (PaydaException e) when (e.Message.Contains("permission", StringComparison.OrdinalIgnoreCase)) { return null; }
        var groups = FirestoreValue.Map(fields.Get("snippets"));
        var result = new List<PaydaSnippet>();
        foreach (var category in groups.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            foreach (var item in FirestoreValue.ListOf(groups[category]).OfType<Dictionary<string, object?>>())
            {
                var body = FirestoreValue.Text(item.Get("body")).Trim();
                if (body.Length == 0) continue;
                result.Add(new PaydaSnippet(category, FirestoreValue.Text(item.Get("title")), body));
            }
        }
        return result;
    }

    /// <summary>lastAt (satış, görüşme, engel yazar) imleçten yeni olan kartlar. İmleç yoksa yalnız başlangıç damgası.</summary>
    public async Task<(List<string> Ids, string? Cursor)> ChangedCustomersAsync(string pid, string? cursor, CancellationToken ct = default)
    {
        var query = new JsonObject
        {
            ["from"] = new JsonArray(new JsonObject { ["collectionId"] = "customers" }),
            ["select"] = new JsonObject { ["fields"] = new JsonArray(new JsonObject { ["fieldPath"] = "lastAt" }) },
            ["orderBy"] = new JsonArray(new JsonObject
            {
                ["field"] = new JsonObject { ["fieldPath"] = "lastAt" },
                ["direction"] = cursor is null ? "DESCENDING" : "ASCENDING",
            }),
            ["limit"] = cursor is null ? 1 : 50,
        };
        if (cursor is not null) query["where"] = FieldFilter("lastAt", "GREATER_THAN", new JsonObject { ["timestampValue"] = cursor });
        var rows = await RunQueryAsync($"projects/{pid}", query, ct);
        var ids = rows.Select(r => r.Name.Split('/').Last()).ToList();
        var latest = rows.Select(r => r.Fields.Get("lastAt") as string).Where(s => s is not null).Max(StringComparer.Ordinal);
        return (cursor is null ? [] : ids, latest ?? cursor);
    }

    /// <summary>Kullanıcının KENDİ açık hatırlatmaları (Payda kuralı: çalışan yalnız byUid == uid okur).</summary>
    public async Task<List<PaydaReminder>> MyRemindersAsync(string pid, CancellationToken ct = default)
    {
        var uid = session?.Uid ?? throw new PaydaNotSignedIn();
        var query = new JsonObject
        {
            ["from"] = new JsonArray(new JsonObject { ["collectionId"] = "reminders" }),
            ["where"] = new JsonObject
            {
                ["compositeFilter"] = new JsonObject
                {
                    ["op"] = "AND",
                    ["filters"] = new JsonArray(
                        FieldFilter("byUid", "EQUAL", new JsonObject { ["stringValue"] = uid }),
                        FieldFilter("done", "EQUAL", new JsonObject { ["booleanValue"] = false })),
                },
            },
            ["limit"] = 60,
        };
        var rows = await RunQueryAsync($"projects/{pid}", query, ct);
        return rows.Select(r => new PaydaReminder(r.Name.Split('/').Last(), FirestoreValue.Text(r.Fields.Get("note")),
                FirestoreValue.Number(r.Fields.Get("dueAtMs")), FirestoreValue.Text(r.Fields.Get("phone")),
                FirestoreValue.Text(r.Fields.Get("acc")), FirestoreValue.Bool(r.Fields.Get("done"))))
            .OrderBy(r => r.DueAtMs).ToList();
    }

    static JsonObject FieldFilter(string field, string op, JsonObject value) => new()
    {
        ["fieldFilter"] = new JsonObject { ["field"] = new JsonObject { ["fieldPath"] = field }, ["op"] = op, ["value"] = value },
    };

    async Task<Dictionary<string, object?>?> DocumentAsync(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Environment.Document(path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        using var response = await TransportAsync(request, http, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        var text = await response.Content.ReadAsStringAsync(ct);
        using var doc = Parse(text);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new PaydaException(Message(doc) ?? $"Payda belgesi okunamadı ({(int)response.StatusCode}).");
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("fields", out var fields)
            ? FirestoreValue.Fields(fields) : new();
    }

    async Task<List<(string Name, Dictionary<string, object?> Fields)>> RunQueryAsync(string? parent, JsonObject query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Environment.RunQuery(parent))
        {
            Content = new StringContent(new JsonObject { ["structuredQuery"] = query }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        using var response = await TransportAsync(request, http, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        using var doc = Parse(text);
        if (response.StatusCode != HttpStatusCode.OK || doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new PaydaException(Message(doc) ?? $"Payda sorgusu okunamadı ({(int)response.StatusCode}).");
        var rows = new List<(string, Dictionary<string, object?>)>();
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (!row.TryGetProperty("document", out var document) || !document.TryGetProperty("name", out var name)) continue;
            rows.Add((name.GetString() ?? "", document.TryGetProperty("fields", out var f) ? FirestoreValue.Fields(f) : new()));
        }
        return rows;
    }

    // ---------- Yazma (Payda callable) ----------

    public async Task<JsonNode?> CallAsync(string name, JsonObject data, bool slow = false, CancellationToken ct = default)
    {
        if (TelegramSupport.CarriesUsername(data)) await RequireUsernameSupportAsync(data["pid"]?.DeepClone(), ct);
        return await SendCallAsync(name, data, slow, ct);
    }

    /// <summary>Sunucu kullanıcı adını tanıdığını bir kez söyledi (olumsuz cevap saklanmaz: Payda her an güncellenebilir).</summary>
    volatile bool usernamesSupported;

    /// <summary>
    /// Eski Payda "@mia99" yazısını reddetmez, "99" numarası sanıp BAŞKA müşteriye yazar. Bu yüzden kullanıcı adı taşıyan her
    /// kayıttan önce sunucuya sorulur; tanımıyorsa kayıt hiç gönderilmez.
    /// </summary>
    async Task RequireUsernameSupportAsync(JsonNode? pid, CancellationToken ct)
    {
        if (usernamesSupported) return;
        try { await SendCallAsync("logTouch", new JsonObject { ["pid"] = pid, ["phone"] = TelegramSupport.Probe, ["acc"] = "" }, false, ct); }
        catch (PaydaException e) when (TelegramSupport.Accepted(e.Message)) { usernamesSupported = true; return; }
        catch (PaydaException e) when (!TelegramSupport.Refused(e.Message)) { throw; }
        throw new PaydaException(TelegramSupport.NotYet);
    }

    async Task<JsonNode?> SendCallAsync(string name, JsonObject data, bool slow, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Environment.Callable(name))
        {
            Content = new StringContent(new JsonObject { ["data"] = data }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        using var response = await TransportAsync(request, slow ? slowHttp : http, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonNode? json = null;
        try { json = JsonNode.Parse(text); } catch (JsonException) { }
        if (json is JsonObject obj && obj["error"] is JsonObject error)
            throw new PaydaException((string?)error["message"] ?? "Payda işlemi reddetti.");
        if (response.StatusCode == HttpStatusCode.NotFound) throw new PaydaMissingEndpoint(name);
        if (response.StatusCode != HttpStatusCode.OK) throw new PaydaException($"Payda işlemi tamamlanamadı ({(int)response.StatusCode}).");
        return (json as JsonObject)?["result"];
    }

    // ---------- Ağ ----------

    async Task<JsonObject> PostJsonAsync(Uri url, JsonObject body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        return await SendJsonAsync(request, http, ct);
    }

    async Task<JsonObject> SendJsonAsync(HttpRequestMessage request, HttpClient client, CancellationToken ct)
    {
        using var response = await TransportAsync(request, client, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        try { return JsonNode.Parse(text) as JsonObject ?? new JsonObject(); } catch (JsonException) { return new JsonObject(); }
    }

    static async Task<HttpResponseMessage> TransportAsync(HttpRequestMessage request, HttpClient client, CancellationToken ct)
    {
        try { return await client.SendAsync(request, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new PaydaException("Payda’ya ulaşılamadı: " + e.Message);
        }
    }

    static JsonDocument Parse(string text)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }

    static string? Message(JsonDocument doc)
    {
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0];
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("error", out var error)) return null;
        var raw = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) ? m.GetString() ?? "" : error.ToString();
        return Translate(raw);
    }

    static string? Message(JsonObject json) =>
        json["error"] is JsonObject error ? Translate((string?)error["message"] ?? "") : null;

    static string? Translate(string raw) => raw switch
    {
        "INVALID_PASSWORD" or "EMAIL_NOT_FOUND" or "INVALID_LOGIN_CREDENTIALS" => "E-posta ya da şifre yanlış.",
        "USER_DISABLED" => "Bu Payda hesabı kapatılmış.",
        _ when raw.StartsWith("TOO_MANY_ATTEMPTS") => "Çok fazla deneme; biraz sonra tekrar dene.",
        "" => null,
        _ => raw,
    };
}
