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
    /// <summary>Payda'dan aktarıldıysa kaynağı: kategori, başlık ve en son eşitlenen metin. Elle eklenen yanıtta boş.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PaydaCategory { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PaydaTitle { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PaydaBody { get; set; }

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

    /// <summary>
    /// Payda'dan aktarılmış yanıtları Payda'daki güncel metne çeker (banka/IBAN ya da fiyat Payda'da değişince kısayol eskisini
    /// yapıştırmasın). Kullanıcının burada kendi değiştirdiği yanıta dokunulmaz; Payda'da silinen metnin yanıtı kalır.
    /// Bağı olmayan eski aktarımlar: metni aynıysa bağlanır; aktarıldığından beri hiç düzenlenmemişse ve başlığı Payda'da tek bir
    /// metninkiyle aynıysa o metnin eski kopyasıdır. Dönüş: metni değişen yanıtlar; <paramref name="linked"/>: yalnız bağ yazıldı.
    /// </summary>
    public List<ReadyReply> SyncWithPayda(IReadOnlyList<PaydaSnippet> snippets, out bool linked)
    {
        linked = false;
        var updated = new List<ReadyReply>();
        if (snippets.Count == 0) return updated;
        foreach (var reply in Replies)
        {
            var target = Source(reply, snippets);
            if (target is null) continue;
            var previousLabel = reply.PaydaTitle;
            var firstLink = reply.PaydaBody is null;
            var untouched = firstLink || Same(reply.Content, reply.PaydaBody!);
            if (firstLink || reply.PaydaCategory != target.Category || reply.PaydaTitle != target.DisplayTitle) linked = true;
            reply.PaydaCategory = target.Category;
            reply.PaydaTitle = target.DisplayTitle;
            if (previousLabel is not null && reply.Label == previousLabel) reply.Label = target.DisplayTitle;
            if (!Same(reply.PaydaBody ?? "", target.Body)) { reply.PaydaBody = target.Body; linked = true; }
            if (!untouched || Same(reply.Content, target.Body)) continue;
            reply.Content = target.Body;
            updated.Add(reply);
        }
        return updated;
    }

    static bool Same(string a, string b) => a.Trim() == b.Trim();

    PaydaSnippet? Source(ReadyReply reply, IReadOnlyList<PaydaSnippet> snippets)
    {
        if (reply.PaydaTitle is { } title)
        {
            var named = snippets.Where(s => s.Category == reply.PaydaCategory && s.DisplayTitle == title).ToList();
            if (named.Count == 1) return named[0];
            // Başlık/kategori değişti ya da aynı başlıktan iki tane var: metni aynı olan.
            return snippets.FirstOrDefault(s => Same(s.Body, reply.PaydaBody ?? reply.Content));
        }
        if (snippets.FirstOrDefault(s => Same(s.Body, reply.Content)) is { } same) return same;
        if ((reply.ModifiedAt - reply.CreatedAt).Duration() > TimeSpan.FromSeconds(2)) return null;
        var titled = snippets.Where(s => s.DisplayTitle == reply.Label.Trim()).ToList();
        return titled.Count == 1 && Existing(titled[0].Body) is null ? titled[0] : null;
    }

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
