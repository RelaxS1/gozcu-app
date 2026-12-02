namespace Gozcu.Core;

/// <summary>
/// Noktalama düzeltici — Almanca cümle kuralı (Mac: GozcuCore/GermanSentenceFormatter.swift, aynı kural ve testler).
/// Her cümlenin ilk kelimesi büyük (metin başı, . ! ? ve satır sonu sonrası), cümle içi kelimeler küçük; Sie/Ihnen/Ihr…
/// olduğu gibi kalır; noktalama silinir; boşluk ve satır sonları korunur.
/// </summary>
public static class GermanSentenceFormatter
{
    public static readonly HashSet<string> PreservedWords = ["sie", "ihnen", "ihr", "ihre", "ihrem", "ihren", "ihrer", "ihres"];
    static readonly System.Globalization.CultureInfo De = System.Globalization.CultureInfo.GetCultureInfo("de-DE");

    public static string Format(string text)
    {
        var output = new System.Text.StringBuilder();
        var word = new System.Text.StringBuilder();
        var atStart = true;
        void Flush()
        {
            if (word.Length == 0) return;
            var raw = word.ToString();
            var lower = raw.ToLower(De);
            if (PreservedWords.Contains(lower)) output.Append(raw);
            else if (atStart) output.Append(char.ToUpper(lower[0], De)).Append(lower, 1, lower.Length - 1);
            else output.Append(lower);
            word.Clear();
            atStart = false;
        }
        foreach (var ch in text ?? "")
        {
            if (char.IsLetterOrDigit(ch)) word.Append(ch);
            else if (char.IsWhiteSpace(ch))
            {
                Flush();
                output.Append(ch);
                if (ch is '\n' or '\r') atStart = true;
            }
            else
            {
                Flush();
                if (ch is '.' or '!' or '?') atStart = true;
            }
        }
        Flush();
        return output.ToString();
    }
}

/// <summary>Kullanıcının seçtiği genel kısayol ("Ctrl+Alt+N"). Harf/rakam/boşluk en az Ctrl, Alt ya da Win ister; F tuşları tek başına olabilir.</summary>
public sealed record Shortcut(bool Ctrl, bool Alt, bool Shift, bool Win, int Key)
{
    public static readonly Shortcut Default = new(true, true, false, false, 'N');

    public static string KeyName(int vk) => vk switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        0x20 => "Boşluk",
        _ => "",
    };

    static int KeyCode(string name)
    {
        if (name.Length == 1 && (char.IsAsciiLetterUpper(name[0]) || char.IsAsciiDigit(name[0]))) return name[0];
        if (name.Length == 1 && char.IsAsciiLetterLower(name[0])) return char.ToUpperInvariant(name[0]);
        if (name is "Boşluk" or "Space") return 0x20;
        if (name.Length is 2 or 3 && (name[0] is 'F' or 'f') && int.TryParse(name[1..], out var n) && n is >= 1 and <= 24) return 0x6F + n;
        return 0;
    }

    public bool IsFunctionKey => Key is >= 0x70 and <= 0x87;
    public bool IsValid => KeyName(Key).Length > 0 && (IsFunctionKey || Ctrl || Alt || Win);

    public override string ToString() =>
        string.Join("+", new[] { Ctrl ? "Ctrl" : null, Alt ? "Alt" : null, Shift ? "Shift" : null, Win ? "Win" : null, KeyName(Key) }.Where(p => !string.IsNullOrEmpty(p)));

    public static Shortcut? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool ctrl = false, alt = false, shift = false, win = false;
        var key = 0;
        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            switch (part.ToLowerInvariant())
            {
                case "ctrl": case "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                case "win": win = true; break;
                default:
                    if (key != 0) return null;
                    key = KeyCode(part);
                    if (key == 0) return null;
                    break;
            }
        }
        var result = new Shortcut(ctrl, alt, shift, win, key);
        return result.IsValid ? result : null;
    }

    /// <summary>RegisterHotKey değiştiricileri (MOD_ALT 1, MOD_CONTROL 2, MOD_SHIFT 4, MOD_WIN 8).</summary>
    public uint Modifiers => (Alt ? 1u : 0) | (Ctrl ? 2u : 0) | (Shift ? 4u : 0) | (Win ? 8u : 0);
}
