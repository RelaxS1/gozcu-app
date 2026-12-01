import Foundation

/// Firestore REST belge değerlerini (`{"stringValue": …}`, `{"mapValue": {"fields": …}}`) düz Swift değerlerine çevirir.
enum FirestoreValue {
    static func decode(_ value: Any?) -> Any? {
        guard let object = value as? [String: Any], let (kind, raw) = object.first else { return nil }
        switch kind {
        case "stringValue", "timestampValue", "referenceValue": return raw as? String
        case "integerValue": return (raw as? String).flatMap(Int64.init) ?? (raw as? NSNumber)?.int64Value
        case "doubleValue": return (raw as? NSNumber)?.doubleValue ?? (raw as? String).flatMap(Double.init)
        case "booleanValue": return raw as? Bool
        case "nullValue": return nil
        case "arrayValue": return ((raw as? [String: Any])?["values"] as? [Any] ?? []).map { decode($0) as Any }
        case "mapValue": return fields((raw as? [String: Any])?["fields"])
        default: return raw
        }
    }

    static func fields(_ raw: Any?) -> [String: Any] {
        var result: [String: Any] = [:]
        for (key, value) in raw as? [String: Any] ?? [:] { if let decoded = decode(value) { result[key] = decoded } }
        return result
    }

    static func number(_ value: Any?) -> Double {
        if let int = value as? Int64 { return Double(int) }
        if let double = value as? Double { return double }
        if let string = value as? String { return Double(string) ?? 0 }
        return 0
    }

    /// `[{name: …}]` ya da `["…"]` biçimindeki listelerden adları çıkarır.
    static func names(_ value: Any?) -> [String] {
        (value as? [Any] ?? []).compactMap { item in
            if let text = item as? String { return text.trimmingCharacters(in: .whitespaces) }
            if let map = item as? [String: Any], let name = map["name"] as? String { return name.trimmingCharacters(in: .whitespaces) }
            return nil
        }.filter { !$0.isEmpty }
    }
}
