import Foundation

/// Fiyat listesi metninden, yazılan fiyatın geçtiği satıra bakarak satış kategorisini TAHMİN eder.
/// Yalnız verilen kategorilerden birini döndürür; emin değilse nil.
/// Her kategori kendi adıyla ve bilinen eş anlamlılarıyla aranır; satırda EN ÖNCE geçen kazanır
/// (eşitlikte uzun olan: "Dominachat" satırında "chat" değil "domina" sayılır).
public enum CategoryGuesser {
    public static func guess(price: DetectedPrice, priceList: String, categories: [String]) -> String? {
        let lines = priceList.split(whereSeparator: \.isNewline).map(String.init)
        guard let line = lines.first(where: { PriceDetector.lastPrice(in: $0)?.amount == price.amount }) else { return nil }
        return guess(line: line, categories: categories)
    }

    public static func guess(line: String, categories: [String]) -> String? {
        let folded = TextFolding.fold(line)
        var best: (category: String, offset: Int, length: Int)?
        for category in categories {
            for alias in aliases(for: category) {
                guard let range = folded.range(of: alias) else { continue }
                let offset = folded.distance(from: folded.startIndex, to: range.lowerBound)
                if best == nil || offset < best!.offset || (offset == best!.offset && alias.count > best!.length) {
                    best = (category, offset, alias.count)
                }
            }
        }
        return best?.category
    }

    /// Kategori adı + bilinen karşılıkları (Almanca/İngilizce fiyat listeleri için).
    static func aliases(for category: String) -> [String] {
        let name = TextFolding.fold(category)
        var result = [name]
        let groups: [(keys: [String], aliases: [String])] = [
            (["foto", "resim", "bild", "pic"], ["bilder", "bild", "foto", "fotograf", "resim", "pics", "photo"]),
            (["video"], ["videos", "video", "vid"]),
            (["sexchat"], ["sexchat", "sex chat", "chat"]),
            (["sohbet"], ["sohbet", "chat"]),
            (["domina"], ["domina", "dominachat"]),
            (["dick", "rating"], ["dickrating", "dick rating", "dick-rating", "rating", "bewertung"]),
            (["bahsis", "tip"], ["bahsis", "trinkgeld", "tip"]),
        ]
        for group in groups where group.keys.contains(where: { name.contains($0) }) {
            result.append(contentsOf: group.aliases)
        }
        return Array(Set(result)).filter { !$0.isEmpty }
    }
}
