using Gozcu.Core;

namespace Gozcu.App;

/// <summary>
/// Gözcü'nün genel kısayolları tek yerde: hangi araç hangi birleşimi kullanıyor. Aynı birleşimi iki araç isterse ikincisi
/// kaydedilmez ve sayfasında "bunu şu araç kullanıyor" uyarısı çıkar (RegisterHotKey yalnız "kullanımda" der, kimin
/// kullandığını söylemez; aynı süreçte bile ikinci kayıt sessizce düşer).
/// Sahipler: Noktalama düzeltici (RegisterHotKey) ve Ekran Çeviri "Yazdığımı çevir" (RegisterHotKey).
/// Hazır Yanıtlar ve OtoTıklayıcı klavye KANCASIDIR, birleşim almaz: Ctrl/Alt/Win basılıyken Hazır Yanıtlar eşleşmeyi
/// sıfırlar ve tuşu geçirir, OtoTıklayıcı klavye tetiğini başlatmaz. Gözcü'nün enjekte ettiği tuşlar (Ekran Çeviri'nin
/// Ctrl+A/C/V'si dâhil, <see cref="Native.GozcuMark"/>) iki kancada da sayılmaz.
/// </summary>
public static class Hotkeys
{
    public const string Sentence = "Noktalama düzeltici";
    public const string Translate = "Ekran Çeviri (Yazdığımı çevir)";

    static readonly object Gate = new();
    static readonly Dictionary<string, (uint Mods, uint Key)> Claims = new();

    /// <summary>Kaydedilen birleşimi sahibine yazar (değiştirici bitleri MOD_ALT 1, MOD_CONTROL 2, MOD_SHIFT 4, MOD_WIN 8).</summary>
    public static void Claim(string owner, uint modifiers, uint key)
    {
        lock (Gate) Claims[owner] = (modifiers & 0xF, key);
    }

    public static void Release(string owner)
    {
        lock (Gate) Claims.Remove(owner);
    }

    /// <summary>Bu birleşimi kullanan BAŞKA Gözcü aracı (yoksa null).</summary>
    public static string? OwnerOf(uint modifiers, uint key, string except)
    {
        lock (Gate)
            foreach (var (owner, claim) in Claims)
                if (owner != except && claim.Mods == (modifiers & 0xF) && claim.Key == key) return owner;
        return null;
    }

    /// <summary>Kayıtlı bütün kısayollar (sayfalarda "Gözcü'nün kısayolları" listesi).</summary>
    public static IReadOnlyList<(string Owner, uint Mods, uint Key)> All()
    {
        lock (Gate)
            return Claims.OrderBy(c => c.Key, StringComparer.Ordinal)
                .Select(c => (Owner: c.Key, Mods: c.Value.Mods, Key: c.Value.Key)).ToList();
    }

    public static string ConflictMessage(string owner, string combo) =>
        $"{combo} kısayolunu Gözcü’de {owner} kullanıyor; başka bir kısayol seç.";

    /// <summary>Noktalama düzelticinin kaydı (Shell ve sınama aynı yoldan geçer): birleşimi başka bir Gözcü aracı
    /// kullanıyorsa kaydetmez ve nedenini döner; kaydedince sahipliği yazar. Hata metni ya da null.</summary>
    public static string? ApplySentence(SentenceFixer fixer, bool enabled, Shortcut? shortcut)
    {
        if (enabled && shortcut is { IsValid: true } wanted && OwnerOf(wanted.Modifiers, (uint)wanted.Key, Sentence) is { } owner)
        {
            fixer.Apply(false, null);
            Release(Sentence);
            return ConflictMessage(owner, wanted.ToString());
        }
        var problem = fixer.Apply(enabled, shortcut);
        if (fixer.Active is { } active) Claim(Sentence, active.Modifiers, (uint)active.Key);
        else Release(Sentence);
        return problem;
    }
}
