import GozcuCore
import SwiftUI

/// Sohbetten doldurulan kayıt formu — Payda'nın tek formunun aynası (Hesap → Tür → Banka → Liste → Üslup).
/// Her zaman ALMADI (görüşme) olarak açılır; sağdaki Tutar kutusuna tutar girilince ALDI (satış) olur, silinince geri döner.
/// Seçeneklerin hepsi Payda'dan gelir (sahip 2026-12-07); kayıt yalnız "Kaydet" ile gider.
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
    /// Payda "Tür"ü: aldıysa ne aldı, almadıysa ne istedi (Payda web'de de iki durumda aynı alan).
    @State private var kind = ""
    @State private var tone = ""
    @State private var priceList = PaydaProjectConfig.notShown
    @State private var note = ""
    @State private var want = ""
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

    /// Almadı: "Ne istedi?" seçenekleri (Payda listesi). Karttaki Cam/Buluşma istiyor'dan açıldıysa ve Payda'da o tür
    /// yoksa, Payda web'deki aynı düğmenin kaydı seçili gelir.
    private var touchChoices: [PaydaCategories.TouchOption] {
        var options = bridge.touchOptions
        if let initialWant, !options.contains(where: { $0.code == initialWant }) {
            options.insert(.init(id: "hizli:" + initialWant, label: initialWant == "bulusma" ? "Buluşma istiyor" : "Cam istiyor",
                                 code: initialWant), at: 0)
        }
        return options
    }
    private var chosenTouch: PaydaCategories.TouchOption? { touchChoices.first { $0.id == kind } }
    /// "Cam istiyor" ya da "Buluşma" seçili: hiçbir şey gösterilmedi (banka Görmedi, liste Göstermedim, sonuç Almadı).
    private var camChosen: Bool { !isSale && PaydaCategories.meansNothingShown(code: chosenTouch?.code ?? "") }

    private func applyCamRule() {
        guard camChosen else { return }
        bankSeen = "yok"
        priceList = PaydaProjectConfig.notShown
        outcome = "refused"
    }

    /// Aldı ↔ Almadı geçişinde tür korunur (Payda'da tek alan); satılamayan talep (cam/buluşma) satışta temizlenir.
    private func keepKindValid() {
        if isSale, !bridge.saleOptions.contains(kind) { kind = "" }
        if !isSale, !kind.isEmpty, chosenTouch == nil { kind = "" }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 10) {
                ToolIcon(symbol: isSale ? "cart.fill.badge.plus" : "bubble.left.and.text.bubble.right.fill",
                         tint: isSale ? .green : .purple, size: 28)
                VStack(alignment: .leading, spacing: 1) {
                    Text(isSale ? "Aldı · satış" : "Almadı · görüşme").font(.title3.weight(.bold))
                    Text(isSale ? "Tutar girildi; satış olarak kaydedilecek." : "Aldıysa sağa tutarı yaz; satışa döner.")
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
        .onChange(of: isSale) { keepKindValid() }
        .task { bridge.refreshFromPayda(); await bridge.refreshRates() }
    }

    // MARK: - Sol: görüşme / satış alanları

    @ViewBuilder private func leftColumn(_ config: PaydaProjectConfig) -> some View {
        Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 9) {
            row("Müşteri", source: customerSource) {
                TextField("+41 79 … veya @kullanıcıadı", text: $phone).textFieldStyle(.roundedBorder).font(.body.monospacedDigit())
                    .accessibilityLabel("Müşteri numarası veya Telegram kullanıcı adı")
            }
            row("Hesap", source: bridge.accountSource(for: bridge.currentChat) ?? draft?.account?.source) { picker($account, config.accounts) }
            if isSale {
                // ALDI — Payda'nın satış kapıları: tür · banka · fiyat listesi · üslup (sunucu txn.js ile aynı).
                row("Ne aldı?", source: draft?.category?.source) {
                    if bridge.saleOptions.isEmpty {
                        Text("Payda’da satış türü tanımlı değil — Payda → Ayarlar").font(.caption).foregroundStyle(.orange)
                    } else {
                        picker($kind, bridge.saleOptions)
                    }
                }
                row("Para hangi bankaya?", source: draft?.bank?.source) { picker($bank, config.banks, allowEmpty: config.banks.count <= 1) }
                priceListRow(config)
                if !config.tones.isEmpty {
                    row("Üslup", source: draft?.tone?.source) { picker($tone, config.tones) }
                }
                row("Not", source: nil) { TextField("İsteğe bağlı", text: $note).textFieldStyle(.roundedBorder) }
            } else {
                // ALMADI — Payda'nın görüşme kapıları: ne istedi · banka gördü mü · fiyat listesi · sonuç (logTouch ile aynı).
                row("Ne istedi?", source: camChosen ? "\(chosenTouch?.label ?? "Cam istiyor"): hiçbir şey gösterilmedi"
                    : (kind.isEmpty || draft?.category == nil ? nil : "Sohbetten önerildi, düzeltebilirsin")) {
                    Picker("", selection: $kind) {
                        Text(Self.unspecifiedWant).tag("")
                        ForEach(touchChoices, id: \.id) { Text($0.label).tag($0.id) }
                    }
                    .labelsHidden()
                    .onChange(of: kind) { applyCamRule() }
                }
                row("Banka gördü mü?", source: camChosen ? nil : draft?.bank?.source) {
                    Picker("", selection: $bankSeen) {
                        Text("Görmedi").tag("yok")
                        ForEach(config.banks, id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden()
                    .disabled(camChosen)
                }
                priceListRow(config)
                row("Sonuç", source: nil) {
                    Picker("", selection: $outcome) { ForEach(Self.outcomes, id: \.0) { Text($0.1).tag($0.0) } }
                        .pickerStyle(.segmented).labelsHidden()
                }
                row("Ayrıntı", source: nil) {
                    TextField("İsteğe bağlı, ör. 6 video + 10 resim", text: $want).textFieldStyle(.roundedBorder)
                }
            }
        }
        .animation(.easeOut(duration: 0.15), value: isSale)
    }

    private func priceListRow(_ config: PaydaProjectConfig) -> some View {
        row("Fiyat listesi", source: !isSale && camChosen ? nil : draft?.priceList.source) {
            picker($priceList, [PaydaProjectConfig.notShown] + config.priceListTitles)
                .disabled(!isSale && camChosen)
        }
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
        tone = draft.tone?.value ?? ""
        priceList = draft.priceList.value
        if let category = draft.category?.value,
           let option = touchChoices.first(where: { $0.label.localizedCaseInsensitiveCompare(category) == .orderedSame }) {
            kind = option.id
        }
        if let amount = draft.amount?.value { want = "\(draft.category.map { $0.value + " · " } ?? "")\(amount) \(draft.currency?.value ?? "")" }
        bankSeen = draft.bank?.value ?? "yok"
        if !initialAmount.isEmpty { amountText = initialAmount }
        if let initialWant, let chosen = touchChoices.first(where: { $0.code == initialWant }) {
            kind = chosen.id
            amountText = ""
        }
        applyCamRule()
    }

    private var customerSource: String {
        guard let read = draft?.phone?.source else { return "Numara ya da Telegram kullanıcı adı (@ad)" }
        if TelegramID.peer(of: draft?.phone?.value) != nil { return "Kullanıcı adı yok: Telegram kimliğiyle kaydedilir. Numarasını biliyorsan onu yaz." }
        return bridge.currentChat?.fromMemory == true ? "Bu kişi için daha önce yazdığın; yanlışsa düzelt" : read
    }

    private func submit() async {
        error = ""
        let number = PaydaPhone.normalizeTyped(phone)
        guard !number.isEmpty || phone.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            error = "Müşteri: geçerli numara ya da Telegram kullanıcı adı yaz (ör. @aliveli — en az 4 karakter; harf, rakam, alt çizgi)."
            return
        }
        guard !account.isEmpty else { error = "Hesap seç."; return }
        let ok: Bool
        if let amount {
            guard bridge.saleOptions.isEmpty || bridge.saleOptions.contains(kind) else { error = "Ne aldı? Seç."; return }
            guard !bridge.saleOptions.isEmpty else { error = "Payda’da satış türü tanımlı değil; Payda → Ayarlar’dan ekle."; return }
            guard bridge.config?.tones.isEmpty != false || !tone.isEmpty else { error = "Üslup seç."; return }
            guard (bridge.config?.banks.count ?? 0) <= 1 || !bank.isEmpty else { error = "Para hangi bankaya girdi? Banka seç."; return }
            ok = await bridge.submitSale(clientTxnID: clientTxnID, phone: number, account: account,
                                         bank: bank.isEmpty ? (bridge.config?.banks.first ?? "") : bank, amount: amount,
                                         currency: currency, category: kind, tone: tone, priceList: priceList, note: note)
        } else {
            guard !number.isEmpty else { error = "Görüşme için müşteri numarası ya da kullanıcı adı gerekli."; return }
            let text = want.trimmingCharacters(in: .whitespaces)
            guard !bankSeen.isEmpty else { error = "Banka gördü mü? Seç — görmediyse “Görmedi”."; return }
            let option = chosenTouch
            if camChosen { applyCamRule() }   // sohbetten gelen öneri ezilmiş olsa bile kayıt "hiçbir şey gösterilmedi"
            // Payda web gibi: ayrıntı yazılmadıysa "ne istiyor" metni seçilen türün adıdır; karttan gelen hızlı talepte
            // Payda'nın aynı düğmesinin metni.
            let label = option.map { $0.id.hasPrefix("hizli:") ? PaydaCategories.quickWant(code: $0.code) : $0.label }
            ok = await bridge.submitTouch(phone: number, account: account, wantCode: option?.code ?? "",
                                          want: text.isEmpty ? (label ?? Self.unspecifiedWant) : text,
                                          outcome: outcome, bank: bankSeen, priceList: priceList)
        }
        if ok { close() } else { error = bridge.message }
    }
}
