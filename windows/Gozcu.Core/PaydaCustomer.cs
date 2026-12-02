using System.Globalization;
using System.Text.Json;

namespace Gozcu.Core;

/// <summary>Firestore REST belge değerlerini ({"stringValue": …}, {"mapValue": {"fields": …}}) düz değerlere çevirir.</summary>
public static class FirestoreValue
{
    public static object? Decode(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in value.EnumerateObject())
        {
            var raw = property.Value;
            switch (property.Name)
            {
                case "stringValue" or "timestampValue" or "referenceValue":
                    return raw.ValueKind == JsonValueKind.String ? raw.GetString() : raw.ToString();
                case "integerValue":
                    if (raw.ValueKind == JsonValueKind.String && long.TryParse(raw.GetString(), out var parsed)) return parsed;
                    return raw.ValueKind == JsonValueKind.Number && raw.TryGetInt64(out var number) ? number : null;
                case "doubleValue":
                    if (raw.ValueKind == JsonValueKind.Number) return raw.GetDouble();
                    return double.TryParse(raw.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
                case "booleanValue":
                    return raw.ValueKind == JsonValueKind.True;
                case "nullValue":
                    return null;
                case "arrayValue":
                    var list = new List<object?>();
                    if (raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array)
                        foreach (var item in values.EnumerateArray()) list.Add(Decode(item));
                    return list;
                case "mapValue":
                    return raw.ValueKind == JsonValueKind.Object && raw.TryGetProperty("fields", out var fields)
                        ? Fields(fields) : new Dictionary<string, object?>();
                default:
                    return raw.ToString();
            }
        }
        return null;
    }

    public static Dictionary<string, object?> Fields(JsonElement raw)
    {
        var result = new Dictionary<string, object?>();
        if (raw.ValueKind != JsonValueKind.Object) return result;
        foreach (var property in raw.EnumerateObject())
        {
            var decoded = Decode(property.Value);
            if (decoded is not null) result[property.Name] = decoded;
        }
        return result;
    }

    public static double Number(object? value) => value switch
    {
        long l => l,
        int i => i,
        double d => d,
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0,
        _ => 0,
    };

    public static string Text(object? value) => value as string ?? "";
    public static bool Bool(object? value) => value is true;

    /// <summary>[{name: …}] ya da ["…"] biçimindeki listelerden adlar.</summary>
    public static List<string> Names(object? value)
    {
        var result = new List<string>();
        if (value is not List<object?> list) return result;
        foreach (var item in list)
        {
            var name = item switch
            {
                string s => s,
                Dictionary<string, object?> map when map.TryGetValue("name", out var n) && n is string ns => ns,
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(name)) result.Add(name.Trim());
        }
        return result;
    }

    public static Dictionary<string, object?> Map(object? value) => value as Dictionary<string, object?> ?? new();
    public static List<object?> ListOf(object? value) => value as List<object?> ?? [];
    public static object? Get(this Dictionary<string, object?> map, string key) => map.TryGetValue(key, out var v) ? v : null;
}

/// <summary>Payda müşteri kartının (projects/{pid}/customers/{tel}) Gözcü'de gösterilen özeti.</summary>
public sealed class PaydaCustomer
{
    public sealed record Purchase(double AtMs, string Category, string Account, string Bank, double Amount, string Currency, double AmountTry);

    public string Phone { get; }
    public int Count { get; }
    public double TotalTry { get; }
    public List<string> Accounts { get; }
    public string Note { get; }
    public List<Purchase> Purchases { get; }
    public List<PaydaTouch> Touches { get; }
    public bool Blocked { get; }
    /// <summary>Payda'da "Dolandırıcı" olarak işaretli (her zaman engelle birlikte gelir).</summary>
    public bool Fraud { get; }
    public string BlockNote { get; }
    public string BlockedByName { get; }
    public string FraudNote { get; }
    public string? RedLine { get; }

    public PaydaCustomer(string phone, Dictionary<string, object?> fields)
    {
        Phone = phone;
        Count = (int)FirestoreValue.Number(fields.Get("count"));
        TotalTry = FirestoreValue.Number(fields.Get("totalTry"));
        Accounts = FirestoreValue.Names(fields.Get("accounts"));
        Note = FirestoreValue.Text(fields.Get("note"));
        Purchases = FirestoreValue.ListOf(fields.Get("purchases")).OfType<Dictionary<string, object?>>().Select(m => new Purchase(
            FirestoreValue.Number(m.Get("atMs")), FirestoreValue.Text(m.Get("cat")), FirestoreValue.Text(m.Get("acc")),
            FirestoreValue.Text(m.Get("bank")), FirestoreValue.Number(m.Get("amount")), FirestoreValue.Text(m.Get("cur")),
            FirestoreValue.Number(m.Get("amountTry")))).ToList();
        Touches = FirestoreValue.ListOf(fields.Get("touches")).OfType<Dictionary<string, object?>>().Select(m => new PaydaTouch(
            FirestoreValue.Text(m.Get("acc")), FirestoreValue.Text(m.Get("outcome")), FirestoreValue.Text(m.Get("want")),
            FirestoreValue.Number(m.Get("atMs")), FirestoreValue.Bool(m.Get("bankSeen")), FirestoreValue.Text(m.Get("bank")))).ToList();
        Blocked = FirestoreValue.Bool(fields.Get("blocked"));
        var rawNote = FirestoreValue.Text(fields.Get("blockNote"));
        var fraudNote = FirestoreValue.Text(fields.Get("fraudNote"));
        // Eski Payda "fraud" alanını yazmaz: Gözcü'nün "DOLANDIRICI · …" notu da işarettir.
        Fraud = PaydaFraud.IsFraud(FirestoreValue.Bool(fields.Get("fraud")), Blocked, rawNote);
        BlockNote = PaydaFraud.DisplayNote(Fraud && fraudNote.Length > 0 ? fraudNote : rawNote);
        FraudNote = PaydaFraud.DisplayNote(fraudNote);
        var fraudBy = FirestoreValue.Text(fields.Get("fraudByName"));
        BlockedByName = Fraud && fraudBy.Length > 0 ? fraudBy : FirestoreValue.Text(fields.Get("blockedByName"));
        var line = FirestoreValue.Map(fields.Get("aiProfil")).Get("kirmiziCizgi") as string;
        RedLine = line is null or "yok" ? null : line;
    }

    public PaydaRisk.Result NoPurchaseRisk(int threshold) => PaydaRisk.Evaluate(Count, Purchases.Count, Touches, threshold);

    public List<PaydaHistory.Line> History(int limit = 5) => PaydaHistory.Lines(
        Purchases.Select(p => new PaydaHistory.Purchase(p.AtMs, p.Account, p.Bank, p.Amount, p.Currency)), Touches, limit);

    public double? LastRecordMs
    {
        get
        {
            var all = Purchases.Select(p => p.AtMs).Concat(Touches.Select(t => t.AtMs)).ToList();
            return all.Count == 0 ? null : all.Max();
        }
    }

    public PaydaListStatus Status(int threshold) =>
        PaydaListStatus.Classify(true, Count, Purchases.Count, Touches, Blocked, Fraud, threshold);
}
