using System.Text.Json;
using System.Windows;
using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>
    /// Payda akışının hız ve titremesizlik kuralları (sahte Payda; ağ yok):
    /// 1) liste işareti için çekilen kart, o sohbete tıklayınca ağ beklemeden ANINDA açılır (ikinci istek gitmez);
    /// 2) yeni mesajla pencere başlığı değişince ("(1) WhatsApp") kart sıfırlanmaz (ses metni, onay korunur);
    /// 3) kayıttan (Cam istiyor) sonra kart boşalıp "yükleniyor"a düşmez, eldeki kart yenisi gelene dek kalır.
    /// </summary>
    static async Task PaydaFlowTest(Report r)
    {
        var fake = new FakePayda();
        var store = new MemorySessionStore();
        store.Save("payda-live", JsonSerializer.Serialize(new PaydaClient.Session("uid", "sinama@ornek.test", "T", "R", DateTimeOffset.Now.AddHours(1))));
        var service = new PaydaService(new AppSettings { ProjectId = "pid" }, Application.Current.Dispatcher, store, persists: false, handler: fake);
        service.LoadPreview(PreviewConfig, PreviewChat(), null);
        int CustomerCalls() => fake.Calls.Count(c => c.Url.Contains("/customers/"));

        // 1) Paylaşılan önbellek
        var other = PreviewChat() with { Phone = "+41790000002" };
        service.RequestListStatuses([other.Phone!]);
        for (var i = 0; i < 40 && service.ListEntryFor(other.Phone!) is null; i++) await Task.Delay(100);
        var afterList = CustomerCalls();
        service.OnChat(other);
        var instant = service.CustomerState;
        await Task.Delay(400);
        r.Check(service.ListEntryFor(other.Phone!) is not null && instant == CustomerState.Found && CustomerCalls() == afterList,
            "liste işareti için çekilen kart sohbete tıklayınca ANINDA açıldı (ikinci istek yok)",
            $"durum {instant} · müşteri isteği {afterList} → {CustomerCalls()}");

        // 2) Pencere başlığı değişince sıfırlanmaz
        var chatChanged = 0;
        service.ChatChanged += () => chatChanged++;
        service.OnChat(other with { WindowTitle = "(1) Ferdium - Mia - WhatsApp" });
        r.Check(chatChanged == 0 && service.CurrentChat?.WindowTitle.StartsWith("(1)") == true,
            "yeni mesajla pencere başlığı değişince kart sıfırlanmadı", $"ChatChanged {chatChanged}");
        service.OnChat(PreviewChat() with { Phone = "+41790000003" });
        r.Check(chatChanged == 1, "başka kişiye geçince kart sıfırlandı", $"ChatChanged {chatChanged}");
        service.OnChat(other);

        // 3) Kayıttan sonra kart boşalmaz
        for (var i = 0; i < 30 && service.CustomerState != CustomerState.Found; i++) await Task.Delay(100);
        var states = new List<CustomerState>();
        void Watch() => states.Add(service.CustomerState);
        service.Changed += Watch;
        var saved = await service.QuickCamAsync();
        for (var i = 0; i < 30 && fake.Calls.Count(c => c.Url.Contains("/customers/")) <= afterList; i++) await Task.Delay(100);
        await Task.Delay(300);
        service.Changed -= Watch;
        r.Check(saved && !states.Contains(CustomerState.Loading) && service.CustomerState == CustomerState.Found,
            "kayıttan sonra kart boşalmadı (yükleniyor'a düşmeden tazelendi)", string.Join(",", states.Distinct()));

        // 4) Payda'daki değişiklik yeniden başlatmadan gelir: hesap, banka, liste ve ortak metin; açık müşteri kartı sıfırlanmaz.
        static string Names(params string[] items) => """{"arrayValue":{"values":[DEGERLER]}}""".Replace("DEGERLER",
            string.Join(",", items.Select(i => """{"stringValue":"DEGER"}""".Replace("DEGER", i))));
        static string Project(string account, string bank, string list) =>
            """{"fields":{"name":{"stringValue":"Demo"},"accounts":HESAPLAR,"banks":BANKALAR,"fiyatListeBasliklari":LISTELER}}"""
                .Replace("HESAPLAR", Names("Mia", account)).Replace("BANKALAR", Names("Akbank", bank)).Replace("LISTELER", Names(list));
        static string Content(string body) =>
            """{"fields":{"snippets":{"mapValue":{"fields":{"Banka Bilgileri":{"arrayValue":{"values":[{"mapValue":{"fields":{"title":{"stringValue":"Almancı Revolut"},"body":{"stringValue":"GOVDE"}}}}]}}}}}}}"""
                .Replace("GOVDE", body);
        fake.ProjectBody = Project("Lara", "Ziraat", "Liste 1");
        fake.ContentBody = Content("eski IBAN");
        var changes = 0;
        service.SnippetsChanged += () => changes++;
        await service.SyncNowAsync(true);
        var replies = new RepliesStore(Path.Combine(Path.GetTempPath(), "gozcu-yanit-" + Guid.NewGuid() + ".json"), persists: false);
        replies.SyncPayda(service.Snippets);
        replies.Import([("Almancı Revolut", "/alm", "eski IBAN")]);
        fake.ProjectBody = Project("Shirin", "Twint", "Liste 2");
        fake.ContentBody = Content("yeni IBAN");
        var card = service.Customer;
        service.RefreshFromPayda();
        for (var i = 0; i < 40 && (changes < 2 || service.Config?.Accounts.Contains("Shirin") != true); i++) await Task.Delay(50);
        var synced = replies.SyncPayda(service.Snippets);
        r.Check(service.Config is { } fresh && fresh.Accounts.Contains("Shirin") && fresh.Banks.Contains("Twint") && fresh.PriceListTitles.SequenceEqual(["Liste 2"]),
            "Payda'da eklenen hesap, banka ve liste yeniden başlatmadan geldi", string.Join(",", service.Config?.Accounts ?? []));
        r.Check(service.Snippets.Single().Body == "yeni IBAN" && synced == 1 && replies.Library.Replies.Single().Content == "yeni IBAN",
            "Payda'da değişen metin kartta ve kısayolda yenilendi", $"{service.Snippets.FirstOrDefault()?.Body} · {synced}");
        r.Check(ReferenceEquals(card, service.Customer) && service.CustomerState == CustomerState.Found, "yenilemede açık müşteri kartı sıfırlanmadı");

        // Canlıdaki eski Payda "@mia99"u "99" numarası sanardı: kayıt hiç gönderilmez, nedeni yazılır; Payda güncellenince açılır.
        fake.OldServer = true;
        var before = fake.Calls.Count;
        var savedOnOld = await service.SubmitTouchAsync("@mia99", "Mia", "", "Belirtmedi", "refused", "yok", PaydaProjectConfig.NotShown);
        var saleOnOld = await service.SubmitSaleAsync("eski-1", "@mia99", "Mia", "Akbank", 50, "TL", "Video", "Samimi", PaydaProjectConfig.NotShown, "");
        r.Check(!savedOnOld && !saleOnOld && service.Message == TelegramSupport.NotYet && !fake.Calls.Skip(before).Any(c => c.Body.Contains("mia99")),
            "eski Payda'ya kullanıcı adıyla kayıt gönderilmedi (yanlış müşteriye yazılmaz)", service.Message);
        fake.OldServer = false;
        r.Check(await service.SubmitTouchAsync("@mia99", "Mia", "", "Belirtmedi", "refused", "yok", PaydaProjectConfig.NotShown)
                && fake.Calls.Last(c => c.Url.EndsWith("/logTouch")).Body.Contains("@mia99"), "Payda güncellenince kullanıcı adıyla kayıt kendiliğinden açıldı", service.Message);

        // 5) Telegram: kullanıcı adıyla kart, formdan kayıt, kişiye bağlı hafıza ve aynı adlı iki kişi.
        var tg = new ChatIdentity("Ferdium", "Ferdium", "Ferdium - Telegram - Telegram Web", IntPtr.Zero, "@AliVeli", null) { IsTelegram = true, PeerId = "42" };
        service.OnChat(tg);
        for (var i = 0; i < 30 && service.CustomerState != CustomerState.Found; i++) await Task.Delay(100);
        r.Check(service.CustomerState == CustomerState.Found && fake.Calls.Any(c => Uri.UnescapeDataString(c.Url).EndsWith("/customers/@aliveli")),
            "Telegram kullanıcı adıyla müşteri kartı açıldı", fake.Calls.Last().Url);
        service.OnChat(tg with { Phone = null, ChatName = "Anna", WindowTitle = "Ferdium - Telegram - 2" });
        r.Check(service.CurrentChat is { Phone: "@AliVeli", FromMemory: true }, "profil kapalıyken kullanıcı adı kişi kimliğinden hatırlandı");
        service.OnChat(tg with { Phone = null, ChatName = "Anna", PeerId = "43" });
        r.Check(service.CurrentChat is { Phone: null }, "aynı görünen adlı başka kişiye kullanıcı adı yapışmadı");
        var desktop = new ChatIdentity("Telegram", "Telegram", "Telegram", IntPtr.Zero, null, "Anna") { IsTelegram = true };
        service.OnChat(desktop);
        await service.SubmitTouchAsync("@anna_one", "Mia", "", "Belirtmedi", "refused", "yok", PaydaProjectConfig.NotShown);
        var sent = fake.Calls.Last(c => c.Url.EndsWith("/logTouch")).Body;
        service.OnChat(null);
        service.OnChat(desktop);
        var remembered = service.CurrentChat?.Phone;
        await service.SubmitTouchAsync("@anna_two", "Mia", "", "Belirtmedi", "refused", "yok", PaydaProjectConfig.NotShown);
        service.OnChat(null);
        service.OnChat(desktop);
        r.Check(sent.Contains("@anna_one") && remembered == "@anna_one" && service.CurrentChat is { Phone: null },
            "Telegram uygulamasında ad hatırlandı; aynı adlı ikinci kişi çıkınca ad kimseye bağlanmadı", $"{PaydaPhone.Mask(remembered)} → {service.CurrentChat?.Phone ?? "yok"}");

        // Telegram uygulamasında bilgi sütunundan okunan ad: sütun kapanınca da bilinir, aynı adlı ikinci kişide bırakılır.
        var read = desktop with { Phone = "@Lara_K", ChatName = "Lara", PeerId = "@lara_k", WindowTitle = "Lara" };
        service.OnChat(read);
        service.OnChat(null);
        service.OnChat(read with { Phone = null, PeerId = null });
        var kept = service.CurrentChat;
        service.OnChat(read with { Phone = "@lara_iki", PeerId = "@lara_iki" });
        var second = service.CurrentChat?.Phone;
        service.OnChat(null);
        service.OnChat(read with { Phone = null, PeerId = null });
        r.Check(kept is { Phone: "@Lara_K", FromMemory: true } && second == "@lara_iki" && service.CurrentChat is { Phone: null },
            "Telegram uygulaması: sütunda okunan ad sütun kapanınca hatırlandı; aynı adlı ikinci kişi karışmadı", $"{PaydaPhone.Mask(kept?.Phone)} · {PaydaPhone.Mask(second)}");
    }
}
