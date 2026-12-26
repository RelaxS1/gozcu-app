import Foundation

/// Kullanıcı adı olmayan Telegram kişisinin Payda anahtarı: "@tg__<kimlik>". Kimlik kişiye özeldir, hiç değişmez ve her cihazda aynıdır.
/// Payda bu yazımı kullanıcı adı olarak kabul eder; Telegram art arda iki alt çizgiye izin vermediği için gerçek bir adla çakışamaz.
/// (Windows: Gozcu.Core/TelegramId.cs.)
public enum TelegramID {
    private static let prefix = "@tg__"

    /// Grup/kanal (eksi kimlik) ve Telegram'ın kendi hesabı için nil.
    public static func key(_ peer: String?) -> String? {
        guard let peer, peer != "777000", (3...20).contains(peer.count), peer.allSatisfy({ $0.isASCII && $0.isNumber }) else { return nil }
        return prefix + peer
    }

    /// Anahtarın taşıdığı kimlik; numara ya da gerçek kullanıcı adıysa nil.
    public static func peer(of value: String?) -> String? {
        guard let value, value.lowercased().hasPrefix(prefix) else { return nil }
        let peer = String(value.dropFirst(prefix.count))
        return key(peer) == nil ? nil : peer
    }

    /// Ekrandaki yazım: "Telegram #4102"; öbür değerler olduğu gibi.
    public static func display(_ value: String?) -> String? { peer(of: value).map { "Telegram #\($0)" } ?? value }
}
