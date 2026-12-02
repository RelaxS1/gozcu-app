import Foundation

/// Kullanıcının yazdığı metinde Payda'da kayıtlı bir banka adı geçiyor mu? Birden çoksa en SON geçen.
public enum BankDetector {
    public static func lastBank(in text: String, banks: [String]) -> String? {
        var best: (name: String, offset: Int)?
        for bank in banks {
            guard let offset = TextFolding.lastWordMatch(of: bank, in: text) else { continue }
            if best == nil || offset > best!.offset || (offset == best!.offset && bank.count > best!.name.count) {
                best = (bank, offset)
            }
        }
        return best?.name
    }
}
