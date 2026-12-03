using System.Text.Json;

namespace Gozcu.Core;

/// <summary>
/// "Dolandırıcı" işareti. Payda'nın yeni sürümü <c>fraud: true</c> yazar; eski sürüm yalnız engeller ve notu saklar.
/// Gözcü notu "DOLANDIRICI · …" diye başlatır: işaret Payda güncellenmeden de her kartta ve Payda'nın engel notunda görünür.
/// (Mac: GozcuCore/Payda/PaydaFraud.swift — aynı kural.)
/// </summary>
public static class PaydaFraud
{
    public const string Marker = "DOLANDIRICI";

    public static string Note(string text)
    {
        var trimmed = (text ?? "").Trim();
        if (HasMarker(trimmed)) return trimmed;
        return trimmed.Length == 0 ? Marker : $"{Marker} · {trimmed}";
    }

    public static bool HasMarker(string note) => TextFolding.Fold((note ?? "").Trim()).StartsWith("dolandirici", StringComparison.Ordinal);

    public static bool IsFraud(bool flag, bool blocked, string note) => flag || (blocked && HasMarker(note));

    public static string DisplayNote(string note)
    {
        var trimmed = (note ?? "").Trim();
        if (!HasMarker(trimmed)) return note ?? "";
        return trimmed[Marker.Length..].TrimStart(' ', '·', ':', '-', '—', '–');
    }
}

/// <summary>
/// GitHub "son sürüm" yanıtından bu platformun paketi (Mac: GozcuCore/ReleaseUpdate.swift — aynı kural).
/// Etiket v2.3.0, paket adı önek + sürüm + sonek, bütünlük "digest" (sha256).
/// </summary>
public sealed record ReleaseUpdate(string Version, string AssetName, Uri DownloadUrl, string? Sha256)
{
    public const string Repository = "RelaxS1/gozcu-app";
    public static readonly Uri LatestUrl = new($"https://api.github.com/repos/{Repository}/releases/latest");

    public sealed record Published(string Version, ReleaseUpdate? Package);

    public static ReleaseUpdate? Parse(string json, string assetPrefix, string assetSuffix) =>
        ReadPublished(json, assetPrefix, assetSuffix)?.Package;

    /// <summary>Kararlı sürüm etiketi, bu platformun paketinden bağımsız olarak doğrulanır.</summary>
    public static Published? ReadPublished(string json, string assetPrefix, string assetSuffix)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True) return null;
            if (!root.TryGetProperty("tag_name", out var tagEl) || tagEl.ValueKind != JsonValueKind.String || tagEl.GetString() is not { } tag)
                return null;
            var version = tag.StartsWith('v') ? tag[1..] : tag;
            if (Components(version) is null) return null;
            return new Published(version, ReadPackage(root, version, assetPrefix, assetSuffix));
        }
        catch (JsonException) { return null; }
    }

    static ReleaseUpdate? ReadPackage(JsonElement root, string version, string assetPrefix, string assetSuffix)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var wanted = assetPrefix + version + assetSuffix;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object || !asset.TryGetProperty("name", out var name)
                || name.ValueKind != JsonValueKind.String || name.GetString() != wanted) continue;
            if (!asset.TryGetProperty("browser_download_url", out var link) || link.ValueKind != JsonValueKind.String
                || !Uri.TryCreate(link.GetString(), UriKind.Absolute, out var url)) return null;
            if (url.Scheme != "https" || !(url.Host == "github.com" || url.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))) return null;
            string? sha = null;
            if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String
                && digest.GetString() is { } raw && raw.StartsWith("sha256:", StringComparison.Ordinal))
            {
                var hex = raw["sha256:".Length..].ToLowerInvariant();
                if (hex.Length == 64 && hex.All(Uri.IsHexDigit)) sha = hex;
            }
            return new ReleaseUpdate(version, wanted, url, sha);
        }
        return null;
    }

    /// <summary>"2.10.0" &gt; "2.9.3"; eksik parça 0 ("2.2" == "2.2.0.0"). Bozuk sürüm hiç yeni sayılmaz.</summary>
    public static bool IsNewer(string candidate, string current)
    {
        if (Components(candidate) is not { } a || Components(current) is not { } b) return false;
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            var x = i < a.Count ? a[i] : 0;
            var y = i < b.Count ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    static List<int>? Components(string version)
    {
        var parts = (version ?? "").Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var numbers = new List<int>();
        foreach (var part in parts)
        {
            if (part.Length == 0 || !part.All(char.IsAsciiDigit) || !int.TryParse(part, out var n)) return null;
            numbers.Add(n);
        }
        return numbers;
    }
}

/// <summary>
/// Payda'daki "Duygu ekle" etiketleri (Mac: GozcuCore/Payda/PaydaVoiceTags.swift — aynı tablo). Metne Türkçe girer
/// ([heyecanlı]), gönderirken İngilizcesine çevrilir ([excited]); bilinmeyen etiket olduğu gibi gider.
/// </summary>
public static class PaydaVoiceTags
{
    public sealed record Group(string Title, IReadOnlyList<string> Tags);

    static readonly (string Title, (string Tr, string En)[] Pairs)[] Table =
    [
        ("Duygu", [("heyecanlı", "excited"), ("mutlu", "happy"), ("üzgün", "sad"), ("kızgın", "angry"), ("şakacı", "playful"),
                   ("yorgun", "tired"), ("sıkılmış", "bored"), ("meraklı", "curious"), ("alaycı", "sarcastic"), ("tehditkâr", "menacing"),
                   ("zayıf", "weak"), ("şaşkın", "surprised")]),
        ("Sesler", [("güler", "laughing"), ("kıkırdar", "chuckling"), ("iç çeker", "sighing"), ("öksürür", "coughing"),
                    ("boğazını temizler", "clears throat"), ("burnunu çeker", "sniffling"), ("esner", "yawning"), ("nefes nefese", "panting"),
                    ("şaşırıp nefes alır", "gasping"), ("küçümser", "scoffing"), ("mırıldanır", "humming"), ("sert nefes verir", "sharp exhale")]),
        ("Söyleyiş", [("fısıldar", "whispering"), ("bağırır", "shouting"), ("yumuşakça", "softly"), ("yavaşça", "slowly"),
                      ("hızlıca", "quickly"), ("şarkı söyler", "singing"), ("duraksar", "pause"), ("sesi titrer", "voice breaking")]),
    ];

    static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    public static List<Group> Groups(string search = "")
    {
        var needle = (search ?? "").Trim().ToLower(Tr);
        return Table.Select(g => new Group(g.Title, g.Pairs.Select(p => p.Tr).Where(t => needle.Length == 0 || t.ToLower(Tr).Contains(needle)).ToList()))
            .Where(g => g.Tags.Count > 0).ToList();
    }

    public static string Translate(string text)
    {
        var map = Table.SelectMany(g => g.Pairs).ToDictionary(p => p.Tr.ToLower(Tr), p => p.En);
        return System.Text.RegularExpressions.Regex.Replace(text ?? "", @"\[([^\]\n]{1,40})\]",
            m => map.TryGetValue(m.Groups[1].Value.Trim().ToLower(Tr), out var en) ? "[" + en + "]" : m.Value);
    }

    public static string Append(string tag, string text)
    {
        text ??= "";
        var space = !(text.Length == 0 || text.EndsWith(' ') || text.EndsWith('\n'));
        return text + (space ? " " : "") + "[" + tag + "] ";
    }
}
