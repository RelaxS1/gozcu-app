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

    public static ReleaseUpdate? Parse(string json, string assetPrefix, string assetSuffix)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
            if (!root.TryGetProperty("tag_name", out var tagEl) || tagEl.GetString() is not { } tag) return null;
            var version = tag.StartsWith('v') ? tag[1..] : tag;
            if (Components(version) is null) return null;
            var wanted = assetPrefix + version + assetSuffix;
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            foreach (var asset in assets.EnumerateArray())
            {
                if (!asset.TryGetProperty("name", out var n) || n.GetString() != wanted) continue;
                if (!asset.TryGetProperty("browser_download_url", out var u) || !Uri.TryCreate(u.GetString(), UriKind.Absolute, out var url)) return null;
                if (url.Scheme != "https" || !(url.Host == "github.com" || url.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))) return null;
                string? sha = null;
                if (asset.TryGetProperty("digest", out var dg) && dg.GetString() is { } raw && raw.StartsWith("sha256:", StringComparison.Ordinal))
                {
                    var hex = raw["sha256:".Length..].ToLowerInvariant();
                    if (hex.Length == 64 && hex.All(Uri.IsHexDigit)) sha = hex;
                }
                return new ReleaseUpdate(version, wanted, url, sha);
            }
            return null;
        }
        catch (JsonException) { return null; }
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
