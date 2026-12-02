import Foundation

/// Payda'daki "Duygu ekle" ile aynı etiketler (Payda `_SES_ETIKETLER`). Metne Türkçe girer ([heyecanlı]),
/// gönderirken İngilizcesine çevrilir ([excited]) — ElevenLabs v3 yalnız İngilizce etiketi tanır; etiketli metni
/// Payda kendisi v3 sesiyle okur. Bilinmeyen etiket olduğu gibi gider.
public enum PaydaVoiceTags {
    public struct Group: Equatable, Sendable {
        public let title: String
        public let tags: [String]
    }

    static let table: [(String, [(String, String)])] = [
        ("Duygu", [("heyecanlı", "excited"), ("mutlu", "happy"), ("üzgün", "sad"), ("kızgın", "angry"), ("şakacı", "playful"),
                   ("yorgun", "tired"), ("sıkılmış", "bored"), ("meraklı", "curious"), ("alaycı", "sarcastic"), ("tehditkâr", "menacing"),
                   ("zayıf", "weak"), ("şaşkın", "surprised")]),
        ("Sesler", [("güler", "laughing"), ("kıkırdar", "chuckling"), ("iç çeker", "sighing"), ("öksürür", "coughing"),
                    ("boğazını temizler", "clears throat"), ("burnunu çeker", "sniffling"), ("esner", "yawning"), ("nefes nefese", "panting"),
                    ("şaşırıp nefes alır", "gasping"), ("küçümser", "scoffing"), ("mırıldanır", "humming"), ("sert nefes verir", "sharp exhale")]),
        ("Söyleyiş", [("fısıldar", "whispering"), ("bağırır", "shouting"), ("yumuşakça", "softly"), ("yavaşça", "slowly"),
                      ("hızlıca", "quickly"), ("şarkı söyler", "singing"), ("duraksar", "pause"), ("sesi titrer", "voice breaking")]),
    ]

    /// Arama süzgeciyle gruplar (boş arama: hepsi; eşleşmeyen grup düşer).
    public static func groups(matching search: String = "") -> [Group] {
        let needle = search.trimmingCharacters(in: .whitespaces).lowercased(with: TextFolding.locale)
        return table.compactMap { title, pairs in
            let tags = pairs.map(\.0).filter { needle.isEmpty || $0.lowercased(with: TextFolding.locale).contains(needle) }
            return tags.isEmpty ? nil : Group(title: title, tags: tags)
        }
    }

    /// Metindeki Türkçe etiketleri İngilizcesine çevirir: "[heyecanlı] selam" → "[excited] selam".
    public static func translate(_ text: String) -> String {
        var map: [String: String] = [:]
        for (_, pairs) in table { for (tr, en) in pairs { map[tr.lowercased(with: TextFolding.locale)] = en } }
        guard let regex = try? NSRegularExpression(pattern: #"\[([^\]\n]{1,40})\]"#) else { return text }
        let ns = text as NSString
        var output = ""
        var cursor = 0
        for match in regex.matches(in: text, range: NSRange(location: 0, length: ns.length)) {
            output += ns.substring(with: NSRange(location: cursor, length: match.range.location - cursor))
            let inner = ns.substring(with: match.range(at: 1)).trimmingCharacters(in: .whitespaces).lowercased(with: TextFolding.locale)
            output += map[inner].map { "[\($0)]" } ?? ns.substring(with: match.range)
            cursor = match.range.location + match.range.length
        }
        return output + ns.substring(from: cursor)
    }

    /// Etiketi metnin sonuna ekler ("[güler] "); gerekirse önüne boşluk koyar.
    public static func append(_ tag: String, to text: String) -> String {
        let needsSpace = !(text.isEmpty || text.hasSuffix(" ") || text.hasSuffix("\n"))
        return text + (needsSpace ? " " : "") + "[\(tag)] "
    }
}
