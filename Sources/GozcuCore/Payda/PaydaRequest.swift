import Foundation

/// Payda görüşme formundaki "Ne istiyor?" kapalı listesi (public/index.html AI_ETIKET.ISTEK ↔ sunucu ISTEK_KODLARI).
public enum PaydaRequest {
    public static let options: [(code: String, label: String)] = [
        ("foto", "fotoğraf"), ("video", "video"), ("ozel-icerik", "özel içerik"), ("sesli", "sesli"),
        ("goruntulu", "görüntülü"), ("sohbet", "sohbet"), ("bulusma", "buluşma"), ("abonelik", "abonelik"),
        ("bedava", "bedava istiyor"), ("indirim", "indirim"), ("kisisel-bilgi", "kişisel bilgi"), ("belirsiz", "belirsiz"),
    ]

    public static func label(_ code: String) -> String? { options.first { $0.code == code }?.label }

    /// Satış kategorisinden talep kodu (web istemcisinin `_turKodu` eşlemesi + Resim → fotoğraf).
    public static func code(forCategory category: String) -> String? {
        let folded = TextFolding.fold(category)
        if let exact = options.first(where: { TextFolding.fold($0.label) == folded }) { return exact.code }
        switch folded {
        case "resim", "foto", "fotograf", "bilder": return "foto"
        default: return nil
        }
    }
}

/// Sohbet uygulamasındaki açık hesap adını (ör. Ferdium servisi) Payda hesabıyla eşleştirir.
public enum PaydaAccountMatch {
    public static func match(_ serviceName: String, accounts: [String]) -> String? {
        let service = TextFolding.fold(serviceName).trimmingCharacters(in: .whitespaces)
        guard !service.isEmpty else { return nil }
        if let exact = accounts.first(where: { TextFolding.fold($0) == service }) { return exact }
        let containing = accounts.filter {
            let account = TextFolding.fold($0)
            return account.count >= 3 && (service.contains(account) || account.contains(service))
        }
        return containing.count == 1 ? containing[0] : nil
    }
}
