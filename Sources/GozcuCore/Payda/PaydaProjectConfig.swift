import Foundation

/// Payda projesinin satış formu için gereken kapalı kümeleri.
public struct PaydaProjectConfig: Equatable, Sendable {
    public var id: String
    public var name: String
    public var accounts: [String]
    public var banks: [String]
    public var saleCategories: [String]
    public var tones: [String]
    public var priceListTitles: [String]

    public init(id: String, name: String, accounts: [String], banks: [String], saleCategories: [String],
                tones: [String], priceListTitles: [String]) {
        self.id = id
        self.name = name
        self.accounts = accounts
        self.banks = banks
        self.saleCategories = saleCategories
        self.tones = tones
        self.priceListTitles = priceListTitles
    }

    /// Payda projesinde `saleCats` / `tones` alanı HİÇ YOKSA Payda'nın kullandığı varsayılanlar (sunucu txn.js
    /// VARSAYILAN_SALE_CATS / VARSAYILAN_TONES ve web istemcisi aynı).
    public static let defaultSaleCategories = ["Sohbet", "Video", "Resim"]
    public static let defaultTones = ["Samimi", "Resmi", "Arkadaşça"]

    /// Payda'nın "fiyat listesi gösterilmedi" cevabı (`functions/lib/musteri.js` GOSTERMEDIM).
    public static let notShown = "Göstermedim"
}
