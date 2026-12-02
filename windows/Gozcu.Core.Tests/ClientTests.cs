using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

/// <summary>Ağa çıkmayan sahte Payda: istek biçimini (adres, gövde, belirteç) Mac istemcisiyle aynı mı diye ölçer.</summary>
sealed class FakePayda : HttpMessageHandler
{
    public readonly List<(HttpMethod Method, string Url, string Body, string? Auth)> Requests = [];
    public Func<HttpRequestMessage, string, (HttpStatusCode, string)> Respond = (_, _) => (HttpStatusCode.OK, "{}");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request.Method, request.RequestUri!.ToString(), body, request.Headers.Authorization?.ToString()));
        var (status, text) = Respond(request, body);
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }
}

public class ClientTests
{
    const string SignInOk = """{"idToken":"T1","refreshToken":"R1","localId":"uid1","email":"a@b.c","expiresIn":"3600"}""";

    static (PaydaClient Client, FakePayda Fake, MemorySessionStore Store) Make()
    {
        var fake = new FakePayda();
        var store = new MemorySessionStore();
        return (new PaydaClient(PaydaEnvironment.Live, store, fake), fake, store);
    }

    [Fact] public async Task SignInPersistsSessionAndUsesBearer()
    {
        var (client, fake, store) = Make();
        fake.Respond = (r, _) => r.RequestUri!.Host == "identitytoolkit.googleapis.com" ? (HttpStatusCode.OK, SignInOk)
            : (HttpStatusCode.NotFound, """{"error":{"code":404,"message":"not found"}}""");
        await client.SignInAsync("a@b.c", "gizli");
        Assert.Equal("a@b.c", client.SignedInEmail);
        Assert.StartsWith("https://identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key=", fake.Requests[0].Url);
        Assert.Contains("\"returnSecureToken\":true", fake.Requests[0].Body);
        Assert.NotNull(store.Load("payda-live"));
        Assert.Null(await client.CustomerAsync("pid1", "+41 79 123 45 67"));
        Assert.Equal(new[] { "https://firestore.googleapis.com/v1/projects/payda-platform/databases/(default)/documents/projects/pid1/customers/41791234567",
                      "https://firestore.googleapis.com/v1/projects/payda-platform/databases/(default)/documents/projects/pid1/customers/0041791234567" },
            fake.Requests.Skip(1).Select(r => r.Url).ToArray());
        Assert.All(fake.Requests.Skip(1), r => Assert.Equal("Bearer T1", r.Auth));
        var restored = new PaydaClient(PaydaEnvironment.Live, store, fake);
        Assert.Equal("uid1", restored.Uid);
        restored.SignOut();
        Assert.Null(store.Load("payda-live"));
    }

    [Fact] public async Task ExpiredTokenIsRefreshed()
    {
        var store = new MemorySessionStore();
        store.Save("payda-live", JsonSerializer.Serialize(new PaydaClient.Session("uid1", "a@b.c", "OLD", "R1", DateTimeOffset.Now.AddMinutes(-1))));
        var fake = new FakePayda
        {
            Respond = (r, body) => r.RequestUri!.Host == "securetoken.googleapis.com"
                ? (HttpStatusCode.OK, """{"id_token":"NEW","refresh_token":"R2","expires_in":"3600"}""")
                : (HttpStatusCode.OK, """{"name":"x","fields":{"count":{"integerValue":"2"},"fraud":{"booleanValue":true},"blocked":{"booleanValue":true}}}"""),
        };
        var client = new PaydaClient(PaydaEnvironment.Live, store, fake);
        var customer = await client.CustomerAsync("pid1", "41791234567");
        Assert.Equal("https://securetoken.googleapis.com/v1/token?key=" + PaydaEndpoints.ApiKey, fake.Requests[0].Url);
        Assert.Equal("grant_type=refresh_token&refresh_token=R1", fake.Requests[0].Body);
        Assert.Equal("Bearer NEW", fake.Requests[1].Auth);
        Assert.True(customer!.Fraud);
        Assert.Equal(2, customer.Count);
        Assert.Contains("R2", store.Load("payda-live"));
    }

    static async Task<(PaydaClient, FakePayda)> SignedIn(Func<HttpRequestMessage, string, (HttpStatusCode, string)> respond)
    {
        var (client, fake, _) = Make();
        fake.Respond = (r, b) => r.RequestUri!.Host == "identitytoolkit.googleapis.com" ? (HttpStatusCode.OK, SignInOk) : respond(r, b);
        await client.SignInAsync("a@b.c", "gizli");
        return (client, fake);
    }

    [Fact] public async Task CallableShapeAndErrors()
    {
        var (client, fake) = await SignedIn((r, _) => r.RequestUri!.AbsolutePath switch
        {
            "/blockCustomer" => (HttpStatusCode.OK, """{"result":{"ok":true,"fraud":true}}"""),
            "/logTouch" => (HttpStatusCode.BadRequest, """{"error":{"message":"Hangi hesap? zorunlu.","status":"INVALID_ARGUMENT"}}"""),
            _ => (HttpStatusCode.NotFound, "Not Found"),
        });
        var result = await client.CallAsync("blockCustomer", new JsonObject { ["pid"] = "p", ["phone"] = "+41790000006", ["op"] = "block", ["fraud"] = true, ["note"] = "sahte dekont" });
        Assert.True((bool?)result?["fraud"]);
        var call = fake.Requests.Last();
        Assert.Equal("https://europe-west1-payda-platform.cloudfunctions.net/blockCustomer", call.Url);
        using (var body = JsonDocument.Parse(call.Body))
        {
            var data = body.RootElement.GetProperty("data");
            Assert.Equal("block", data.GetProperty("op").GetString());
            Assert.True(data.GetProperty("fraud").GetBoolean());
        }
        var error = await Assert.ThrowsAsync<PaydaException>(() => client.CallAsync("logTouch", new JsonObject { ["pid"] = "p" }));
        Assert.Equal("Hangi hesap? zorunlu.", error.Message);
        await Assert.ThrowsAsync<PaydaMissingEndpoint>(() => client.CallAsync("sesUret", new JsonObject()));
    }

    [Fact] public async Task QueriesProjectsRemindersSnippetsAndChanges()
    {
        var (client, fake) = await SignedIn((r, body) =>
        {
            var url = r.RequestUri!.ToString();
            if (url.EndsWith("/documents:runQuery")) return (HttpStatusCode.OK, """[{"document":{"name":"projects/pidA","fields":{"name":{"stringValue":"Gözcü Demo"}}}}]""");
            if (url.EndsWith("/projects/pidA:runQuery") && body.Contains("reminders"))
                return (HttpStatusCode.OK, """[{"document":{"name":"projects/pidA/reminders/r1","fields":{"note":{"stringValue":"Tekrar yaz"},"dueAtMs":{"integerValue":"5"},"phone":{"stringValue":"+41790000003"},"acc":{"stringValue":"Mia"},"done":{"booleanValue":false}}}}]""");
            if (url.EndsWith("/projects/pidA:runQuery"))
                return (HttpStatusCode.OK, """[{"document":{"name":"projects/pidA/customers/41790000003","fields":{"lastAt":{"timestampValue":"2026-12-01T10:00:00.5Z"}}}},{"readTime":"x"}]""");
            if (url.EndsWith("/shared/content"))
                return (HttpStatusCode.OK, """{"fields":{"snippets":{"mapValue":{"fields":{"Bankalar":{"arrayValue":{"values":[{"mapValue":{"fields":{"title":{"stringValue":"Ziraat IBAN"},"body":{"stringValue":"TR00"}}}},{"mapValue":{"fields":{"title":{"stringValue":"Boş"},"body":{"stringValue":"  "}}}}]}}}}}}}""");
            if (url.EndsWith("/projects/pidA"))
                return (HttpStatusCode.OK, """{"fields":{"name":{"stringValue":"Gözcü Demo"},"accounts":{"arrayValue":{"values":[{"mapValue":{"fields":{"name":{"stringValue":"Lara"}}}},{"stringValue":"Mia"}]}},"musteriEngelEsik":{"integerValue":"3"}}}""");
            return (HttpStatusCode.NotFound, "{}");
        });
        var projects = await client.ProjectsAsync();
        Assert.Equal(("pidA", "Gözcü Demo"), projects.Single());
        Assert.Contains("\"ARRAY_CONTAINS\"", fake.Requests.Last().Body);
        Assert.Contains("\"uid1\"", fake.Requests.Last().Body);
        var (config, threshold) = await client.ProjectAsync("pidA");
        Assert.Equal(new[] { "Lara", "Mia" }, config.Accounts);
        Assert.Equal(new[] { "Sohbet", "Video", "Resim" }, config.SaleCategories);
        Assert.Equal(3, threshold);
        var reminders = await client.MyRemindersAsync("pidA");
        Assert.Equal(("r1", "Mia"), (reminders.Single().Id, reminders.Single().Account));
        Assert.Contains("\"byUid\"", fake.Requests.Last().Body);
        var snippets = await client.SnippetsAsync("pidA");
        Assert.Equal("Ziraat IBAN", snippets!.Single().Title);
        var (_, start) = await client.ChangedCustomersAsync("pidA", null);
        Assert.Equal("2026-12-01T10:00:00.5Z", start);
        Assert.Contains("DESCENDING", fake.Requests.Last().Body);
        var (ids, next) = await client.ChangedCustomersAsync("pidA", start);
        Assert.Equal(new[] { "41790000003" }, ids);
        Assert.Contains("GREATER_THAN", fake.Requests.Last().Body);
        Assert.Equal(start, next);
    }

    [Fact] public void EmulatorUrlsNeverTouchProduction()
    {
        Assert.Equal("http://127.0.0.1:5001/demo-payda/europe-west1/addTxn", PaydaEnvironment.Emulator.Callable("addTxn").ToString());
        Assert.StartsWith("http://127.0.0.1:8080/v1/projects/demo-payda/", PaydaEnvironment.Emulator.Document("projects/x").ToString());
        Assert.StartsWith("http://127.0.0.1:9099/", PaydaEnvironment.Emulator.SignIn().ToString());
    }
}
