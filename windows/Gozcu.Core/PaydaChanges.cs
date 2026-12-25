namespace Gozcu.Core;

/// <summary>
/// Payda'da yapılan değişikliği Gözcü'nün kendiliğinden fark etmesi: ne sıklıkla bakılacağı ve ne değiştiğinin tek
/// satırlık Türkçe özeti. Mac karşılığı GozcuCore/Payda/PaydaChanges.swift (aynı kurallar, aynı metin).
/// </summary>
public static class PaydaChanges
{
    /// <summary>Sohbet uygulaması ya da Gözcü öndeyken 20 sn; kimse bakmıyorken 2 dk (boşuna okuma yapılmasın).</summary>
    public static TimeSpan Interval(bool inUse) => TimeSpan.FromSeconds(inUse ? 20 : 120);

    /// <summary>Zamanlayıcı birkaç saniye oynayabilir; pay bırakılmazsa bir tur atlanır ve 20 sn sessizce 40 sn olur.</summary>
    public static bool IsDue(DateTime last, DateTime now, bool inUse) => now - last >= Interval(inUse) - TimeSpan.FromSeconds(5);

    /// <summary>Listeler sırasıyla aynı mı? (record eşitliği List alanlarında başvuruya bakar, içeriğe değil.)</summary>
    public static bool Same(PaydaProjectConfig a, PaydaProjectConfig b) =>
        a.Id == b.Id && a.Name == b.Name && a.Accounts.SequenceEqual(b.Accounts) && a.Banks.SequenceEqual(b.Banks)
        && a.SaleCategories.SequenceEqual(b.SaleCategories) && a.Tones.SequenceEqual(b.Tones) && a.PriceListTitles.SequenceEqual(b.PriceListTitles);

    /// <summary>Proje ayarlarındaki fark. Yalnız sıra değiştiyse boş döner (haber değeri yok).</summary>
    public static List<string> Describe(PaydaProjectConfig old, PaydaProjectConfig now)
    {
        List<string> parts = [.. Diff("hesap", old.Accounts, now.Accounts), .. Diff("banka", old.Banks, now.Banks),
            .. Diff("tür", old.SaleCategories, now.SaleCategories), .. Diff("üslup", old.Tones, now.Tones),
            .. Diff("fiyat listesi", old.PriceListTitles, now.PriceListTitles)];
        if (old.Name != now.Name) parts.Add("proje adı " + now.Name);
        return parts;
    }

    /// <summary>Hazır notlardaki fark: yeni, silinen ve METNİ değişen (ör. IBAN güncellendi) ayrı yazılır.</summary>
    public static List<string> Describe(IReadOnlyList<PaydaSnippet> old, IReadOnlyList<PaydaSnippet> now)
    {
        var before = Bodies(old);
        var after = Bodies(now);
        var names = before.Keys.Union(after.Keys).OrderBy(n => n.Title, StringComparer.Ordinal).ThenBy(n => n.Category, StringComparer.Ordinal).ToList();
        return [.. Line("yeni hazır not", names.Where(n => !before.ContainsKey(n)).Select(n => n.Title)),
            .. Line("silinen hazır not", names.Where(n => !after.ContainsKey(n)).Select(n => n.Title)),
            .. Line("güncellenen hazır not", names.Where(n => before.TryGetValue(n, out var b) && after.TryGetValue(n, out var a) && !b.SequenceEqual(a)).Select(n => n.Title))];
    }

    /// <summary>Ekranda görünecek cümle; değişiklik yoksa null.</summary>
    public static string? Message(IReadOnlyList<string> parts) => parts.Count == 0 ? null : "Payda’dan geldi: " + string.Join(" · ", parts);

    static Dictionary<(string Category, string Title), List<string>> Bodies(IEnumerable<PaydaSnippet> snippets) =>
        snippets.GroupBy(s => (s.Category, s.DisplayTitle))
            .ToDictionary(g => g.Key, g => g.Select(s => s.Body).OrderBy(b => b, StringComparer.Ordinal).ToList());

    static IEnumerable<string> Diff(string kind, List<string> old, List<string> now) =>
        Line("yeni " + kind, now.Except(old)).Concat(Line("silinen " + kind, old.Except(now)));

    static IEnumerable<string> Line(string label, IEnumerable<string> names)
    {
        var all = names.ToList();
        if (all.Count == 0) return [];
        return [$"{label} {string.Join(", ", all.Take(3))}" + (all.Count > 3 ? $" +{all.Count - 3}" : "")];
    }
}
