using Gozcu.Core;

namespace Gozcu.App;

public static partial class SelfTest
{
    /// <summary>
    /// EFE (3.4.0): okuyucu "Bugün" gün ayırıcısını kişi adı sandı; kullanıcı o "ada" numara kaydedince numara Ferdium'daki
    /// her sohbete yapıştı ve notlar yanlış müşteriye yazıldı. Ad hafızası gün/düğme yazısını asla kullanmamalı, eski bozuk
    /// kayıtları silmeli, hesaba bağlı olmalı. Saf mantık: Payda'ya istek gitmez.
    /// </summary>
    static void NameMemoryTest(Report r)
    {
        static ChatIdentity Chat(string account, string? name) =>
            new("Ferdium", "Ferdium", $"Ferdium - {account} - WhatsApp", IntPtr.Zero, null, name);
        var map = new Dictionary<string, string>
        {
            ["Ferdium|Bugün"] = "+41790000027",          // 3.4.0'ın bıraktığı bozuk kayıt
            ["Ferdium|Pazar"] = "+41790000027",
            ["Ferdium|Engelle"] = "+41790000027",
            ["Ferdium|Anna Müller"] = "+41771234567",    // eski (hesapsız) gerçek kayıt
            ["Ferdium|Destek|Cem"] = "+41790001111",     // yeni (hesaba bağlı) kayıt
        };
        var bad = AppSettings.BadNameKeys(map);
        r.Check(bad.Count == 3 && !bad.Contains("Ferdium|Anna Müller") && !bad.Contains("Ferdium|Destek|Cem"),
            "ad hafızası: gün/düğme yazısına bağlanmış numaralar silinecek, gerçek adlar kalacak", string.Join(", ", bad.Select(b => b.Split('|')[^1])));
        r.Check(PaydaService.RememberedPhone(map, Chat("Hevin", "Bugün")) is null && PaydaService.RememberedPhone(map, Chat("Hevin", "Engelle")) is null,
            "ad hafızası: \"Bugün\" / \"Engelle\" okunsa bile kayıtlı numara yapışmıyor");
        r.Check(PaydaService.RememberedPhone(map, Chat("Hevin", "Anna Müller")) == "+41771234567",
            "ad hafızası: 3.4.1 öncesi kaydedilen gerçek ad hâlâ bulunuyor");
        r.Check(PaydaService.RememberedPhone(map, Chat("Destek", "Cem")) == "+41790001111" && PaydaService.RememberedPhone(map, Chat("Hevin", "Cem")) is null,
            "ad hafızası: yeni kayıt hesaba bağlı (başka hesaptaki aynı ad başka kişi)");
        r.Check(Chat("Hevin", "Cem").NameKey == "Ferdium|Hevin|Cem", "ad hafızası anahtarı hesabı içeriyor", Chat("Hevin", "Cem").NameKey ?? "");

        // Başlık düğmesinin adı içerikten birleşir: varsayılan profil simgesinin adı numaranın önüne düşebilir.
        r.Check(ChatReader.LeadingPhone("default-user ‪+41 79 841 79 53‬ kişi bilgileri için buraya tıklayın") == "+41798417953"
                && ChatReader.LeadingPhone("··· +41 79 841 79 53 çevrimiçi") == "+41798417953"
                && ChatReader.LeadingPhone("+41 79 841 79 53 çevrimiçi") == "+41798417953",
            "başlık düğmesi: simge adı / nokta önekli numara okunuyor");
        r.Check(ChatReader.LeadingPhone("Familie +41 79 841 79 53") is null && ChatReader.LeadingPhone("familie +41 79 841 79 53") is null
                && ChatReader.LeadingPhone("Kişi bilgileri +41 79 841 79 53") is null,
            "başlık düğmesi: grup adının yanındaki katılımcı numarası okunmuyor");
    }
}
