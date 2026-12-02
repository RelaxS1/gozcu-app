using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gozcu.Core;

/// <summary>Bir hazır yanıt: kısayol yazılınca içerik yapıştırılır.</summary>
public sealed class ReadyReply
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Label { get; set; } = "";
    public string Abbreviation { get; set; } = "";
    public string Content { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset ModifiedAt { get; set; } = DateTimeOffset.Now;

    [JsonIgnore]
    public string DisplayTitle => Label.Trim().Length > 0 ? Label.Trim()
        : (Content.Split('\n').FirstOrDefault() is { } first && first.Length > 0 ? (first.Length > 40 ? first[..40] : first) : Abbreviation);
}

public enum ReadyReplyIssueKind { EmptyAbbreviation, WhitespaceInAbbreviation, TooShort, Duplicate, EmptyContent }

public sealed record ReadyReplyIssue(ReadyReplyIssueKind Kind, string Other = "")
{
    public string Message => Kind switch
    {
        ReadyReplyIssueKind.EmptyAbbreviation => "Kısayol boş olamaz.",
        ReadyReplyIssueKind.WhitespaceInAbbreviation => "Kısayolda boşluk olamaz.",
        ReadyReplyIssueKind.TooShort => "Kısayol en az 2 karakter olmalı.",
        ReadyReplyIssueKind.Duplicate => $"Bu kısayol zaten “{Other}” yanıtında var.",
        _ => "İçerik boş olamaz.",
    };
}

/// <summary>Hazır yanıt kitaplığı (%APPDATA%\Gozcu\HazirYanitlar.json). Mac sürümüyle aynı kurallar.</summary>
public sealed class ReadyReplyLibrary
{
    public int Version { get; set; } = 1;
    public bool ExpansionEnabled { get; set; } = true;
    public List<ReadyReply> Replies { get; set; } = [];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Dosya yoksa boş kitaplık; bozuksa hata (sessizce silip üzerine yazmamak için).</summary>
    public static ReadyReplyLibrary Load(string path)
    {
        if (!File.Exists(path)) return new ReadyReplyLibrary();
        return JsonSerializer.Deserialize<ReadyReplyLibrary>(File.ReadAllText(path), Json) ?? new ReadyReplyLibrary();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, overwrite: true);
    }

    public ReadyReplyIssue? Issue(ReadyReply reply)
    {
        var abbreviation = reply.Abbreviation;
        if (abbreviation.Length == 0) return new(ReadyReplyIssueKind.EmptyAbbreviation);
        if (abbreviation.Any(char.IsWhiteSpace)) return new(ReadyReplyIssueKind.WhitespaceInAbbreviation);
        if (abbreviation.Length < 2) return new(ReadyReplyIssueKind.TooShort);
        var other = Replies.FirstOrDefault(r => r.Id != reply.Id && r.Abbreviation == abbreviation);
        if (other is not null) return new(ReadyReplyIssueKind.Duplicate, other.DisplayTitle);
        if (reply.Content.Length == 0) return new(ReadyReplyIssueKind.EmptyContent);
        return null;
    }

    public List<ReadyReply> ActiveReplies => ExpansionEnabled ? Replies.Where(r => r.Enabled && Issue(r) is null).ToList() : [];

    public ReadyReply? Existing(string content) => Replies.FirstOrDefault(r => r.Content.Trim() == content.Trim());

    /// <summary>Hepsi ya da hiçbiri: bir kısayol sorunluysa hiçbir şey eklenmez; sorunlar sırayla döner.</summary>
    public List<ReadyReplyIssue?> Import(IReadOnlyList<(string Label, string Abbreviation, string Content)> items)
    {
        var staged = new ReadyReplyLibrary { Replies = [.. Replies] };
        var issues = new List<ReadyReplyIssue?>();
        var added = new List<ReadyReply>();
        foreach (var item in items)
        {
            var reply = new ReadyReply { Label = item.Label, Abbreviation = item.Abbreviation.Trim(), Content = item.Content };
            var issue = staged.Issue(reply);
            issues.Add(issue);
            if (issue is null) { staged.Replies.Add(reply); added.Add(reply); }
        }
        if (issues.All(i => i is null)) Replies.AddRange(added);
        return issues;
    }
}

/// <summary>Eşleşme olduğunda yapılacak iş.</summary>
public sealed record ReplyMatch(Guid ReplyId, string Content, int DeleteCount, string? Trailing);

/// <summary>
/// Yazılan karakterleri izleyip kısayolu yakalayan saf eşleştirici (Mac ReplyMatcher ile birebir):
/// kelime içinde tetiklenmez; son karakterde tetiklenir (o tuş yutulur); bir kısayol başka birinin başıysa
/// kısa olan boşluk/noktalama ile tetiklenir ve o sonlandırıcı içerikten sonra yeniden yazılır.
/// </summary>
public sealed class ReplyMatcher
{
    sealed record Entry(string Abbreviation, Guid Id, string Content);

    public const int Capacity = 80;
    List<Entry> entries = [];
    readonly List<char> buffer = [];
    (Entry Entry, int End)? pending;

    public ReplyMatcher(IEnumerable<ReadyReply>? replies = null) => Update(replies ?? []);

    public void Update(IEnumerable<ReadyReply> replies)
    {
        entries = replies.Select(r => new Entry(r.Abbreviation, r.Id, r.Content)).OrderByDescending(e => e.Abbreviation.Length).ToList();
        pending = null;
    }

    public bool IsEmpty => entries.Count == 0;

    public void Reset()
    {
        buffer.Clear();
        pending = null;
    }

    public void Backspace()
    {
        if (buffer.Count > 0) buffer.RemoveAt(buffer.Count - 1);
        if (pending is { } p && buffer.Count < p.End) pending = null;
    }

    public static bool IsBoundary(char c) => !char.IsLetterOrDigit(c);

    public ReplyMatch? Type(string text)
    {
        if (entries.Count == 0) return null;
        foreach (var c in text)
        {
            var result = Append(c);
            if (result is not null) return result;
        }
        return null;
    }

    ReplyMatch? Append(char c)
    {
        buffer.Add(c);
        if (buffer.Count > Capacity)
        {
            var overflow = buffer.Count - Capacity;
            buffer.RemoveRange(0, overflow);
            if (pending is { } p) pending = p.End - overflow > 0 ? (p.Entry, p.End - overflow) : null;
        }
        var exact = LongestExactMatch();
        if (exact is not null)
        {
            if (entries.Any(e => e.Abbreviation.Length > exact.Abbreviation.Length && e.Abbreviation.StartsWith(exact.Abbreviation, StringComparison.Ordinal)))
            {
                pending = (exact, buffer.Count);
                return null;
            }
            Reset();
            return new ReplyMatch(exact.Id, exact.Content, exact.Abbreviation.Length - 1, null);
        }
        if (pending is not { } current) return null;
        var start = Math.Max(0, current.End - current.Entry.Abbreviation.Length);
        var tail = new string(buffer.Skip(start).ToArray());
        if (entries.Any(e => e.Abbreviation.StartsWith(tail, StringComparison.Ordinal))) return null;
        if (IsBoundary(c))
        {
            Reset();
            return new ReplyMatch(current.Entry.Id, current.Entry.Content, current.Entry.Abbreviation.Length, c.ToString());
        }
        pending = null;
        return null;
    }

    Entry? LongestExactMatch()
    {
        foreach (var entry in entries)
        {
            var count = entry.Abbreviation.Length;
            if (count > buffer.Count) continue;
            var start = buffer.Count - count;
            var equal = true;
            for (var i = 0; i < count; i++) if (buffer[start + i] != entry.Abbreviation[i]) { equal = false; break; }
            if (!equal) continue;
            if (start > 0 && !IsBoundary(buffer[start - 1])) continue;
            return entry;
        }
        return null;
    }

    /// <summary>Boş bir alana text yazılsaydı genişletmeden sonra ortaya çıkacak metin ("Dene" kutusu ve sınama için).</summary>
    public static string Simulate(string text, IEnumerable<ReadyReply> replies)
    {
        var matcher = new ReplyMatcher(replies);
        var output = new List<char>();
        foreach (var c in text)
        {
            if (c == '\b')
            {
                if (output.Count > 0) output.RemoveAt(output.Count - 1);
                matcher.Backspace();
                continue;
            }
            var match = matcher.Type(c.ToString());
            if (match is null) { output.Add(c); continue; }
            output.RemoveRange(output.Count - Math.Min(match.DeleteCount, output.Count), Math.Min(match.DeleteCount, output.Count));
            output.AddRange(match.Content);
            if (match.Trailing is not null) output.AddRange(match.Trailing);
        }
        return new string(output.ToArray());
    }
}
