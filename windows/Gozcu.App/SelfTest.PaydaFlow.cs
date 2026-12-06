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
    }
}
