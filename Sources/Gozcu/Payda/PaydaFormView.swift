import GozcuCore
import SwiftUI

/// Sohbetten doldurulan kayıt formu. Her zaman GÖRÜŞME olarak açılır; sağdaki Tutar kutusuna tutar
/// girilince SATIŞ'a döner (tutar silinince yeniden görüşme). Kayıt yalnız "Kaydet" ile gider.
@MainActor
struct PaydaFormView: View {
    @ObservedObject var bridge: PaydaBridge
    let close: () -> Void
    /// Yalnız önizleme: forma baştan tutar yazılmış gibi açar.
    var initialAmount = ""
    /// Karttaki "Cam istiyor" / "Buluşma istiyor" hesabı bilinmeden basıldı: form o talep seçili açılır, yalnız hesap seçilir.
    var initialWant: String?

    @State private var draft: SaleDraft?
    @State private var phone = ""
    @State private var account = ""
    @State private var bank = ""
    @State private var amountText = ""
    @State private var currency = "CHF"   // sahip: varsayılan para birimi CHF
    @State private var category = ""
    @State private var tone = ""
    @State private var priceList = PaydaProjectConfig.notShown
    @State private var note = ""
    @State private var want = ""
    @State private var wantCode = ""
    @State private var bankSeen = "yok"   // varsayılan "Görmedi" — tek tek seçmek gerekmesin
    @State private var outcome = "refused"
    @State private var error = ""
    @FocusState private var amountFocused: Bool
    /// Form başına tek kimlik: çift tıklama ya da yeniden deneme Payda'da ikinci satır yazmaz.
    @State private var clientTxnID = UUID().uuidString

    /// Talep seçilmezse Payda'ya giden metin (sunucu `want` metnini zorunlu tutar).
    static let unspecifiedWant = "Belirtmedi"
    private static let outcomes = [("refused", "Almadı"), ("negative", "Olumsuz"), ("nofollow", "Dönmedi")]

    private var amount: Double? {
        Double(amountText.replacingOccurrences(of: ",", with: ".").trimmingCharacters(in: .whitespaces)).flatMap { $0 > 0 ? $0 : nil }
    }
    private var isSale: Bool { amount != nil }
    /// "Cam istiyor" ya da "Buluşma" seçili: hiçbir şey gösterilmedi (banka Görmedi, liste Göstermedim, sonuç Almadı).
    private var camChosen: Bool {
        PaydaCategories.meansNothingShown(code: bridge.touchOptions.first { $0.id == wantCode }?.code ?? "")
    }

    private func applyCamRule() {
        guard camChosen else { return }
        bankSeen = "yok"
        priceList = PaydaProjectConfig.notShown
        outcome = "refused"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 10) {
                ToolIcon(symbol: isSale ? "cart.fill.badge.plus" : "bubble.left.and.text.bubble.right.fill",
                         tint: isSale ? .green : .purple, size: 28)
                VStack(alignment: .leading, spacing: 1) {
                    Text(isSale ? "Satış" : "Görüşme").font(.title3.weight(.bold))
                    Text(isSale ? "Tutar girildi; satış olarak kaydedilecek." : "Tutar girersen satışa döner.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                VStack(alignment: .trailing, spacing: 1) {
                    Text("Görüşülen hesap").font(.caption2).foregroundStyle(.secondary)
                    Text(account.isEmpty ? "seçilmedi" : account).font(.callout.weight(.semibold)).foregroundStyle(account.isEmpty ? .orange : .primary)
                    if let source = bridge.accountSource(for: bridge.currentChat) {
                        Text(source).font(.caption2).foregroundStyle(.purple.opacity(0.85))
                    }
                }
            }
            .animation(.easeOut(duration: 0.15), value: isSale)

            if let config = bridge.config {
                HStack(alignment: .top, spacing: 16) {
                    leftColumn(config).frame(maxWidth: .infinity, alignment: .leading)
                    amountColumn.frame(width: 220)
                }
            } else {
                Text("Payda projesi yüklenmedi. Gözcü → Payda sayfasından giriş yapıp proje seç.").foregroundStyle(.secondary)
            }

            if !error.isEmpty {
                Label(error, systemImage: "exclamationmark.triangle.fill").font(.callout).foregroundStyle(.orange)
                    .textSelection(.enabled)
            }
            HStack {
                Text("Kayıt Payda’nın kendi kurallarından geçer; sen onaylamadan hiçbir şey gönderilmez.")
                    .font(.caption2).foregroundStyle(.tertiary)
                Spacer()
                Button("Vazgeç", action: close).keyboardShortcut(.cancelAction)
                Button(isSale ? "Satışı kaydet" : "Görüşmeyi kaydet") { Task { await submit() } }
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent).tint(isSale ? .green : .purple)
                    .disabled(bridge.busy || bridge.config == nil)
            }
        }
        .padding(18)
        .frame(width: 680)
        .onAppear(perform: fill)
        .task { await bridge.refreshRates() }
    }

    // MARK: - Sol: görüşme / satış alanları

    @ViewBuilder private func leftColumn(_ config: PaydaProjectConfig) -> some View {
        Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 9) {
            row("Müşteri", source: draft?.phone?.source) {
                TextField("+41 79 …", text: $phone).textFieldStyle(.roundedBorder).font(.body.monospacedDigit())
            }
            row("Hesap", source: bridge.accountSource(for: bridge.currentChat) ?? draft?.account?.source) { picker($account, config.accounts) }
            if isSale {
                row("Banka", source: draft?.bank?.source) { picker($bank, config.banks, allowEmpty: config.banks.count <= 1) }
                row("Kategori", source: draft?.category?.source) {
                    Picker("", selection: $category) {
                        if category.isEmpty { Text("—").tag("") }
                        ForEach(bridge.saleOptions, id: \.name) { option in
                            Text(option.definedInPayda ? option.name : "\(option.name) · Payda’da yok").tag(option.name)
                        }
                    }
                    .labelsHidden()
                }
                row("Üslup", source: draft?.tone?.source) { picker($tone, config.tones) }
            } else {
                row("Ne istiyor?", source: camChosen ? "\(bridge.touchOptions.first { $0.id == wantCode }?.label ?? "Cam istiyor"): hiçbir şey gösterilmedi" : (wantCode.isEmpty ? nil : "Sohbetten önerildi, düzeltebilirsin")) {
                    Picker("", selection: $wantCode) {
                        Text(Self.unspecifiedWant).tag("")
                        ForEach(bridge.touchOptions, id: \.id) { Text($0.label).tag($0.id) }
                    }
                    .labelsHidden()
                    .onChange(of: wantCode) { applyCamRule() }
                }
                row("Açıklama", source: nil) {
                    TextField("İsteğe bağlı, ör. 6 video + 10 resim", text: $want).textFieldStyle(.roundedBorder)
                }
                row("Sonuç", source: nil) {
                    Picker("", selection: $outcome) { ForEach(Self.outcomes, id: \.0) { Text($0.1).tag($0.0) } }
                        .pickerStyle(.segmented).labelsHidden()
                }
                row("Banka gördü mü?", source: camChosen ? nil : draft?.bank?.source) {
                    Picker("", selection: $bankSeen) {
                        Text("Görmedi").tag("yok")
                        ForEach(config.banks, id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden()
                    .disabled(camChosen)
                }
            }
            row("Fiyat listesi", source: !isSale && camChosen ? nil : draft?.priceList.source) {
                picker($priceList, config.priceListTitles + [PaydaProjectConfig.notShown])
                    .disabled(!isSale && camChosen)
            }
            if isSale {
                row("Not", source: nil) { TextField("İsteğe bağlı", text: $note).textFieldStyle(.roundedBorder) }
            }
        }
        .animation(.easeOut(duration: 0.15), value: isSale)
    }

    // MARK: - Sağ: tutar

    private var amountColumn: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Tutar").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            HStack(spacing: 6) {
                TextField("0", text: $amountText)
                    .textFieldStyle(.plain)
                    .font(.system(size: 26, weight: .bold, design: .rounded).monospacedDigit())
                    .focused($amountFocused)
                Picker("", selection: $currency) { ForEach(["CHF", "TL", "EUR", "USD"], id: \.self) { Text($0).tag($0) } }
                    .labelsHidden().frame(width: 72)
            }
            .padding(10)
            .background(isSale ? Color.green.opacity(0.12) : Theme.subtleFill, in: RoundedRectangle(cornerRadius: Theme.smallCorner))
            .overlay(RoundedRectangle(cornerRadius: Theme.smallCorner).strokeBorder(isSale ? Color.green.opacity(0.5) : Theme.cardStroke))
            rateLine
            if amountText.isEmpty, let suggested = draft?.amount, let suggestedCurrency = draft?.currency {
                Button {
                    amountText = suggested.value
                    currency = suggestedCurrency.value
                } label: {
                    Label("Sohbette yazdığın: \(suggested.value) \(suggestedCurrency.value)", systemImage: "plus.circle.fill")
                        .font(.caption)
                }
                .buttonStyle(.plain).foregroundStyle(.green)
                .help("Tutara ekle; form satışa döner")
            }
            if isSale {
                Button { amountText = "" } label: { Label("Tutarı sil (görüşmeye dön)", systemImage: "arrow.uturn.backward") .font(.caption) }
                    .buttonStyle(.plain).foregroundStyle(.secondary)
            }
        }
        .padding(12)
        .background(Theme.cardFill, in: RoundedRectangle(cornerRadius: Theme.corner, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: Theme.corner, style: .continuous).strokeBorder(Theme.cardStroke))
    }

    @ViewBuilder private var rateLine: some View {
        if currency != "TL" {
            if let rate = bridge.rates?.rates[currency] {
                Text("1 \(currency) = \(rate.formatted(.number.precision(.fractionLength(2)))) TL" +
                     (amount.map { " → \(($0 * rate).formatted(.number.precision(.fractionLength(0)))) TL" } ?? ""))
                    .font(.caption).foregroundStyle(.secondary)
            } else {
                Text("Canlı kur alınıyor…").font(.caption).foregroundStyle(.orange)
            }
        }
    }

    private func row<Content: View>(_ title: String, source: String?, @ViewBuilder content: () -> Content) -> some View {
        GridRow {
            Text(title).font(.callout).foregroundStyle(.secondary).gridColumnAlignment(.trailing)
            VStack(alignment: .leading, spacing: 2) {
                content()
                if let source { Label(source, systemImage: "sparkles").font(.caption2).foregroundStyle(.purple.opacity(0.85)) }
            }
        }
    }

    private func picker(_ value: Binding<String>, _ options: [String], allowEmpty: Bool = false) -> some View {
        Picker("", selection: value) {
            if allowEmpty || value.wrappedValue.isEmpty { Text("—").tag("") }
            ForEach(options, id: \.self) { Text($0).tag($0) }
        }
        .labelsHidden()
    }

    /// Taslaktan doldurur; TUTAR bilerek boş bırakılır (form görüşme olarak açılır, sohbetteki fiyat öneri olarak durur).
    private func fill() {
        guard let draft = bridge.makeDraft() else { return }
        self.draft = draft
        phone = draft.phone?.value ?? ""
        account = draft.account?.value ?? ""
        bank = draft.bank?.value ?? ""
        currency = draft.currency?.value ?? "CHF"
        category = draft.category?.value ?? ""
        tone = draft.tone?.value ?? ""
        priceList = draft.priceList.value
        if let category = draft.category?.value,
           let option = bridge.touchOptions.first(where: { $0.label.localizedCaseInsensitiveCompare(category) == .orderedSame }) {
            wantCode = option.id
        }
        if let amount = draft.amount?.value { want = "\(draft.category.map { $0.value + " · " } ?? "")\(amount) \(draft.currency?.value ?? "")" }
        bankSeen = draft.bank?.value ?? "yok"
        if !initialAmount.isEmpty { amountText = initialAmount }
        if let initialWant, let chosen = bridge.touchOptions.first(where: { $0.code == initialWant }) {
            wantCode = chosen.id
            amountText = ""
        }
        applyCamRule()
    }

    private func submit() async {
        error = ""
        let number = PaydaPhone.normalize(phone)
        guard !account.isEmpty else { error = "Hesap seç."; return }
        let ok: Bool
        if let amount {
            guard !category.isEmpty, !tone.isEmpty else { error = "Kategori ve üslup seç."; return }
            if bridge.saleOptions.first(where: { $0.name == category })?.definedInPayda == false {
                error = "“\(category)” Payda’da satış kategorisi olarak tanımlı değil; Payda satışı reddeder. Payda → Ayarlar → Satış kategorilerine ekle."
                return
            }
            ok = await bridge.submitSale(clientTxnID: clientTxnID, phone: number, account: account, bank: bank, amount: amount,
                                         currency: currency, category: category, tone: tone, priceList: priceList, note: note)
        } else {
            guard !number.isEmpty else { error = "Görüşme için müşteri numarası gerekli."; return }
            let detail = want.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !bankSeen.isEmpty else { error = "Banka gördü mü? Seç — görmediyse “Görmedi”."; return }
            let option = bridge.touchOptions.first { $0.id == wantCode }
            if camChosen { applyCamRule() }   // sohbetten gelen öneri ezilmiş olsa bile kayıt "hiçbir şey gösterilmedi"
            ok = await bridge.submitTouch(phone: number, account: account, wantCode: option?.code ?? "",
                                          want: option?.requestText(detail: detail) ?? (detail.isEmpty ? Self.unspecifiedWant : detail),
                                          outcome: outcome, bank: bankSeen, priceList: priceList)
        }
        if ok { close() } else { error = bridge.message }
    }
}
