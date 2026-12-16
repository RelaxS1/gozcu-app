import Foundation

/// Sami Bot'a izinsiz çalışma denemesi (bot tarafı iCloud'a JSONL olarak yazar; Gözcü yalnız okur).
/// Yalnız aynı iCloud hesabındaki cihazlardan gelen denemeler görünür.
public struct SamiDeneme: Identifiable, Sendable {
    public let id: String        // listede benzersiz satır kimliği
    public let kayitId: String   // kayıttaki "id" alanı
    public let bilgisayar: String
    public let kullanici: String
    public let ip: String
    public let model: String
    public let surum: String
    public let saatDilimi: String
    public let zaman: String
    public let sebep: String
    public let ts: Double

    public init(id: String, kayitId: String, bilgisayar: String, kullanici: String, ip: String,
                model: String, surum: String, saatDilimi: String, zaman: String, sebep: String, ts: Double) {
        self.id = id
        self.kayitId = kayitId
        self.bilgisayar = bilgisayar
        self.kullanici = kullanici
        self.ip = ip
        self.model = model
        self.surum = surum
        self.saatDilimi = saatDilimi
        self.zaman = zaman
        self.sebep = sebep
        self.ts = ts
    }
}

public extension SamiOnay {
    /// İzinsiz deneme kayıt dosyası (JSONL — her satır bir kayıt).
    static var denemelerURL: URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Mobile Documents/com~apple~CloudDocs/SamiBot/denemeler.jsonl")
    }

    /// Denemeleri oku (en yeni önce). Dosya yoksa/boşsa boş dizi. `limit` kadar son kayıt.
    static func denemeleriOku(from url: URL? = nil, limit: Int = 200) -> [SamiDeneme] {
        let hedef = url ?? denemelerURL
        guard let metin = try? String(contentsOf: hedef, encoding: .utf8) else { return [] }
        var sonuc: [SamiDeneme] = []
        for (i, ham) in metin.split(whereSeparator: \.isNewline).enumerated() {
            let satir = ham.trimmingCharacters(in: .whitespaces)
            guard !satir.isEmpty, let data = satir.data(using: .utf8),
                  let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { continue }
            func alan(_ k: String) -> String {
                if let s = o[k] as? String { return s }
                if let n = o[k] as? NSNumber { return n.stringValue }
                return ""
            }
            let ts = (o["ts"] as? NSNumber)?.doubleValue ?? 0
            let kayitId = alan("id")
            sonuc.append(SamiDeneme(
                id: "\(i)#\(kayitId)#\(ts)", kayitId: kayitId,
                bilgisayar: alan("bilgisayar"), kullanici: alan("kullanici"), ip: alan("ip"),
                model: alan("model"), surum: alan("surum"), saatDilimi: alan("saat_dilimi"),
                zaman: alan("zaman"), sebep: alan("sebep"), ts: ts))
        }
        sonuc.sort { $0.ts > $1.ts }
        return Array(sonuc.prefix(limit))
    }
}
