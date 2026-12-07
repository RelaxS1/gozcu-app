using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

/// <summary>Dolandırıcı notu, Cam istiyor kuralı ve yeni sürüm denetimi (Mac'teki GozcuTests ile aynı beklentiler).</summary>
public class ReleaseTests
{
    [Fact] public void FraudNoteStartsWithMarker()
    {
        Assert.Equal("DOLANDIRICI · sahte dekont", PaydaFraud.Note("sahte dekont"));
        Assert.Equal("DOLANDIRICI", PaydaFraud.Note("  "));
        Assert.Equal("Dolandırıcı · para gelmedi", PaydaFraud.Note("Dolandırıcı · para gelmedi"));
    }

    [Fact] public void OldPaydaNoteMeansFraud()
    {
        Assert.True(PaydaFraud.IsFraud(false, true, "DOLANDIRICI · sahte dekont"));
        Assert.True(PaydaFraud.IsFraud(false, true, "dolandırıcı"));
        Assert.False(PaydaFraud.IsFraud(false, false, "DOLANDIRICI"));
        Assert.False(PaydaFraud.IsFraud(false, true, "spam atıyor"));
        Assert.True(PaydaFraud.IsFraud(true, true, ""));
        Assert.Equal("sahte dekont", PaydaFraud.DisplayNote("DOLANDIRICI · sahte dekont"));
        Assert.Equal("", PaydaFraud.DisplayNote("DOLANDIRICI"));
        Assert.Equal("spam", PaydaFraud.DisplayNote("spam"));
    }

    [Fact] public void CustomerReadsOldPaydaFraud()
    {
        var card = new PaydaCustomer("+41790000006", new Dictionary<string, object?>
        {
            ["blocked"] = true, ["blockNote"] = "DOLANDIRICI · sahte dekont", ["blockedByName"] = "Ece",
        });
        Assert.True(card.Fraud);
        Assert.Equal("sahte dekont", card.BlockNote);
        Assert.Equal(ListStatusKind.Fraud, card.Status(4).Kind);
    }

    [Fact] public void NeedsEntryOnlyForTodayWithoutRecord()
    {
        var now = new DateTime(2026, 12, 2, 18, 0, 0);
        var todayMs = new DateTimeOffset(new DateTime(2026, 12, 2, 10, 0, 0)).ToUnixTimeMilliseconds();
        var yesterdayMs = new DateTimeOffset(new DateTime(2026, 12, 1, 10, 0, 0)).ToUnixTimeMilliseconds();
        Assert.True(PaydaListStatus.NeedsEntry("14:02", null, now));
        Assert.True(PaydaListStatus.NeedsEntry("9.15", yesterdayMs, now));
        Assert.False(PaydaListStatus.NeedsEntry("14:02", todayMs, now));
        Assert.False(PaydaListStatus.NeedsEntry("dün", null, now));
        Assert.False(PaydaListStatus.NeedsEntry(null, null, now));
    }

    [Fact] public void CamMeansNothingShown()
    {
        var options = PaydaCategories.TouchOptions(["Sexchat", "Cam istiyor", "Buluşma"]);
        Assert.True(PaydaCategories.MeansNothingShown(options[0].Code));
        Assert.Equal("bulusma", options[1].Code);
        Assert.True(PaydaCategories.MeansNothingShown(options[1].Code));
        Assert.False(PaydaCategories.MeansNothingShown(options[2].Code));
        Assert.False(PaydaCategories.MeansNothingShown(""));
    }

    const string Json = """
    {"tag_name":"v2.3.0","draft":false,"prerelease":false,"assets":[
      {"name":"Gozcu-Mac-2.3.0.zip","browser_download_url":"https://github.com/RelaxS1/gozcu-app/releases/download/v2.3.0/Gozcu-Mac-2.3.0.zip","digest":"sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"},
      {"name":"Gozcu-Kurulum-2.3.0.exe","browser_download_url":"https://github.com/RelaxS1/gozcu-app/releases/download/v2.3.0/Gozcu-Kurulum-2.3.0.exe","digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}]}
    """;

    [Fact] public void PicksPlatformAsset()
    {
        var win = ReleaseUpdate.Parse(Json, "Gozcu-Kurulum-", ".exe");
        Assert.NotNull(win);
        Assert.Equal("2.3.0", win!.Version);
        Assert.EndsWith("Gozcu-Kurulum-2.3.0.exe", win.DownloadUrl.AbsoluteUri);
        Assert.Equal("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", win.Sha256);
        var mac = ReleaseUpdate.Parse(Json, "Gozcu-Mac-", ".zip");
        Assert.Equal(new string('a', 64), mac!.Sha256);
    }

    [Fact] public void RejectsMissingOrForeignAssets()
    {
        Assert.Null(ReleaseUpdate.Parse(Json.Replace("Gozcu-Kurulum-2.3.0.exe\",\"browser", "Baska.exe\",\"browser"), "Gozcu-Kurulum-", ".exe"));
        Assert.Null(ReleaseUpdate.Parse(Json.Replace("https://github.com/RelaxS1/gozcu-app/releases/download/v2.3.0/Gozcu-Kurulum", "https://kotu.example/Gozcu-Kurulum"), "Gozcu-Kurulum-", ".exe"));
        Assert.Null(ReleaseUpdate.Parse(Json.Replace("\"prerelease\":false", "\"prerelease\":true"), "Gozcu-Kurulum-", ".exe"));
        Assert.Null(ReleaseUpdate.Parse("{bozuk", "Gozcu-Kurulum-", ".exe"));
        Assert.Null(ReleaseUpdate.Parse(Json.Replace("v2.3.0\"", "v2.x\""), "Gozcu-Kurulum-", ".exe"));
    }

    [Fact] public void ReadsPublishedVersionWhilePackageIsMissing()
    {
        const string payload = """{"tag_name":"v3.0.0","assets":[]}""";
        var release = ReleaseUpdate.ReadPublished(payload, "Gozcu-Kurulum-", ".exe");
        Assert.NotNull(release);
        Assert.Equal("3.0.0", release.Version);
        Assert.Null(release.Package);
        Assert.Null(ReleaseUpdate.Parse(payload, "Gozcu-Kurulum-", ".exe"));
        Assert.Null(ReleaseUpdate.ReadPublished("""{"tag_name":"v3.1.0","draft":true}""", "Gozcu-Kurulum-", ".exe"));
    }

    [Theory]
    [InlineData("2.3.0", "2.2.0", true)]
    [InlineData("2.10.0", "2.9.3", true)]
    [InlineData("2.2", "2.2.0", false)]
    [InlineData("2.2.0", "2.2.0.0", false)]
    [InlineData("2.1.9", "2.2.0", false)]
    [InlineData("bozuk", "2.2.0", false)]
    public void ComparesVersions(string candidate, string current, bool newer) => Assert.Equal(newer, ReleaseUpdate.IsNewer(candidate, current));
}

public class VoiceTagTests
{
    [Fact] public void TranslatesTurkishTags() =>
        Assert.Equal("[excited] Hallo [laughing] du [whispering]", PaydaVoiceTags.Translate("[heyecanlı] Hallo [ güler ] du [Fısıldar]"));

    [Fact] public void KeepsUnknownTags() => Assert.Equal("[bilinmeyen] selam [1]", PaydaVoiceTags.Translate("[bilinmeyen] selam [1]"));

    [Fact] public void GroupsMatchPayda()
    {
        Assert.Equal(new[] { "Duygu", "Sesler", "Söyleyiş" }, PaydaVoiceTags.Groups().Select(g => g.Title));
        Assert.Equal(32, PaydaVoiceTags.Groups().Sum(g => g.Tags.Count));
        Assert.Equal(new[] { "nefes nefese", "şaşırıp nefes alır", "sert nefes verir" }, PaydaVoiceTags.Groups("nefes").SelectMany(g => g.Tags));
    }

    [Fact] public void AppendsWithSpace()
    {
        Assert.Equal("selam [güler] ", PaydaVoiceTags.Append("güler", "selam"));
        Assert.Equal("[güler] ", PaydaVoiceTags.Append("güler", ""));
    }
}
