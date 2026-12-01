import Foundation

/// Gözcü'nün doldurduğu bir alan: değer + nereden geldiği (formda gösterilir).
public struct DraftField: Equatable, Sendable {
    public var value: String
    public var source: String

    public init(_ value: String, source: String) {
        self.value = value
        self.source = source
    }
}

/// Satış formu taslağı. Kayıt YALNIZ kullanıcı onaylayınca gider.
public struct SaleDraft: Equatable, Sendable {
    public var phone: DraftField?
    public var account: DraftField?
    public var bank: DraftField?
    public var amount: DraftField?
    public var currency: DraftField?
    public var category: DraftField?
    public var tone: DraftField?
    public var priceList: DraftField
    public var note: String = ""

    /// Payda'nın zorunlu tuttuğu ama henüz boş kalan alanlar (formda işaretlenir).
    public func missing(for project: PaydaProjectConfig) -> [String] {
        var result: [String] = []
        if account == nil, !project.accounts.isEmpty { result.append("Hesap") }
        if bank == nil, project.banks.count > 1 { result.append("Banka") }
        if amount == nil { result.append("Tutar") }
        if category == nil { result.append("Kategori") }
        if tone == nil { result.append("Üslup") }
        return result
    }
}

public enum SaleDraftBuilder {
    /// - Parameters:
    ///   - mappedAccount: bu sohbet uygulaması/oturumu için eşlenmiş Payda hesabı.
    ///   - lastTone: bu hesapta en son seçilen üslup.
    public static func build(phone: String?, context: ChatSaleContext?, project: PaydaProjectConfig,
                             mappedAccount: String?, lastTone: String?) -> SaleDraft {
        let typed = context?.typedTail ?? ""
        var draft = SaleDraft(priceList: DraftField(PaydaProjectConfig.notShown, source: "Bu sohbette fiyat listesi kullanılmadı"))

        if let phone { draft.phone = DraftField(phone, source: "Sohbet başlığı") }

        if let mappedAccount, project.accounts.contains(mappedAccount) {
            draft.account = DraftField(mappedAccount, source: "Açık sohbet uygulamasının hesabı")
        } else if project.accounts.count == 1, let only = project.accounts.first {
            draft.account = DraftField(only, source: "Projede tek hesap")
        }

        if let bank = BankDetector.lastBank(in: typed, banks: project.banks) {
            draft.bank = DraftField(bank, source: "Bu sohbette “\(bank)” yazdın")
        } else if project.banks.count == 1, let only = project.banks.first {
            draft.bank = DraftField(only, source: "Projede tek banka")
        }

        let price = PriceDetector.lastPrice(in: typed)
        if let price {
            draft.amount = DraftField(Self.format(price.amount), source: "Bu sohbette yazdığın son fiyat: “\(price.evidence)”")
            draft.currency = DraftField(price.currency, source: "“\(price.evidence)”")
        }

        if let context {
            // Kullanılan hazır yanıtlardan Payda'da fiyat listesi sayılan başlık.
            for (title, content) in zip(context.usedReplyTitles, context.usedReplyContents).reversed() {
                if let listTitle = project.priceListTitles.first(where: { TextFolding.fold($0) == TextFolding.fold(title) }) {
                    draft.priceList = DraftField(listTitle, source: "Bu sohbette “\(title)” yanıtını kullandın")
                    if let price, let category = CategoryGuesser.guess(price: price, priceList: content, categories: project.saleCategories) {
                        draft.category = DraftField(category, source: "Fiyat listesinde \(draft.amount?.value ?? "") satırından tahmin")
                    }
                    break
                }
            }
            if draft.category == nil, let price {
                for content in context.usedReplyContents.reversed() {
                    if let category = CategoryGuesser.guess(price: price, priceList: content, categories: project.saleCategories) {
                        draft.category = DraftField(category, source: "Kullandığın yanıtta \(draft.amount?.value ?? "") satırından tahmin")
                        break
                    }
                }
            }
        }

        if let lastTone, project.tones.contains(lastTone) {
            draft.tone = DraftField(lastTone, source: "Bu hesapta son seçtiğin")
        } else if let first = project.tones.first {
            draft.tone = DraftField(first, source: "Varsayılan")
        }
        return draft
    }

    static func format(_ amount: Double) -> String {
        amount.rounded() == amount ? String(Int(amount)) : String(format: "%.2f", amount)
    }
}
