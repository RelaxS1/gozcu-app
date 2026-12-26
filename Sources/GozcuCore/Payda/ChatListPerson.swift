import Foundation

/// Listedeki satırın Payda'daki karşılığı (Windows: Gozcu.Core/ChatListPerson.cs).
public enum ChatListPerson: Equatable, Sendable {
    /// Payda anahtarı: numara ya da "@ad".
    case key(String)
    /// Ne numarası ne kullanıcı adı var, daha önce de yazılmamış: "Yeni".
    case unsaved
    /// Kim olduğu bilinmiyor: etiket çizilmez (yanlış "Yeni" yazmaktansa boş).
    case unknown

    /// - Parameter known: bu kişi için hatırlanan numara/kullanıcı adı.
    public static func resolve(read: String?, known: String?, checked: Bool) -> ChatListPerson {
        if let value = ChatMemory.resolve(known: known, read: read).value { return .key(value) }
        return checked ? .unsaved : .unknown
    }

    /// Telegram uygulamasında satır yalnız görünen adla bilinir: listede iki kez geçen ad kimseye bağlanmaz.
    public static func uniqueNames(_ names: [String]) -> Set<String> {
        Set(Dictionary(grouping: names, by: { $0 }).filter { $0.value.count == 1 && !$0.key.isEmpty }.keys)
    }

    /// Windows'taki Telegram uygulaması satırı "Ad, Premium, 3 okunmamış mesaj, …" diye okutur.
    public static func desktopRowName(_ text: String) -> String {
        (text.range(of: ", ").map { String(text[..<$0.lowerBound]) } ?? text).trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
