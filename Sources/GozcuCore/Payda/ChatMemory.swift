import Foundation

/// Kişi → numara/kullanıcı adı hafızasının kuralı (Windows: Gozcu.Core/ChatMemory.cs ile aynı).
/// Değer: numara, "@ad" ya da "" (bu görünen ad birden çok kişide var, kimseye bağlanmaz).
public enum ChatMemory {
    /// Sohbette okunan ile hatırlanandan hangisi müşteri anahtarıdır? Kullanıcı bu kişi için numara yazdıysa Payda kartı numaradadır:
    /// profilde kullanıcı adı okunması kartı değiştirmez.
    public static func resolve(known: String?, read: String?) -> (value: String?, fromMemory: Bool) {
        let known = known?.isEmpty == false ? known : nil
        guard let read else { return (known, known != nil) }
        if let known, PaydaPhone.isUsername(read), !PaydaPhone.isUsername(known) { return (known, true) }
        return (read, false)
    }

    /// - unique: anahtar tek kişiyi gösterir (Telegram kişi kimliği, WhatsApp'ta rehber adı). Telegram'da görünen ad benzersiz değildir.
    /// - typed: kullanıcı elle yazdı (düzeltme sayılır); değilse profilden okundu.
    public static func learn(known: String?, value: String, unique: Bool, typed: Bool) -> String {
        guard let known else { return value }
        if known.isEmpty { return unique ? value : "" }
        if PaydaPhone.canonical(known) == PaydaPhone.canonical(value) { return known }
        if !typed, PaydaPhone.isUsername(value), !PaydaPhone.isUsername(known) { return known }
        return unique ? value : ""
    }
}
