import AppKit
import GozcuCore
import SwiftUI

/// Gözcü → Payda: giriş, proje, hesap eşlemesi ve canlı durum.
@MainActor
struct PaydaPage: View {
    @ObservedObject var bridge: PaydaBridge
    @ObservedObject var replies: ReadyReplies
    let openForm: (PaydaFormMode) -> Void
    var openVoice: () -> Void = {}
    @State private var email = ""
    @State private var password = ""
    @State private var mapAccount = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                PageHeader(section: .payda) { statusPill }
                connectionCard
                if bridge.signedInEmail != nil { projectCard }
                if bridge.config != nil { mappingCard; liveCard; snippetsCard; remindersCard; voiceCard }
                if !bridge.message.isEmpty { Text(bridge.message).font(.callout).foregroundStyle(.secondary).textSelection(.enabled) }
                Text("Gözcü yalnız sohbet başlığındaki numarayı (Telegram’da kullanıcı adını) ve SENİN yazdıklarını (banka adı, fiyat, kullandığın hazır yanıt) okur; müşterinin mesajlarını okumaz. İpuçları yalnız bellekte durur, kayıttan sonra ya da 6 saat sonra silinir. Payda’ya yazma yalnız formdaki Kaydet ile, Payda’nın kendi yetki ve kurallarından geçerek olur.")
                    .font(.caption).foregroundStyle(.tertiary)
            }
            .padding(Theme.pagePadding)
            .frame(maxWidth: 860, alignment: .leading)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .task {
            await bridge.refreshRates()
            await bridge.refreshConfig()   // Payda'da sonradan eklenen hesaplar sayfa açılınca gelsin
        }
    }

    @ViewBuilder private var statusPill: some View {
        if bridge.signedInEmail == nil { StatusPill(text: "Giriş yapılmadı", kind: .warning) }
        else if bridge.config == nil { StatusPill(text: "Proje seçilmedi", kind: .warning) }
        else { StatusPill(text: bridge.settings.environment == .live ? "Canlı · bağlı" : "Test (emülatör) · bağlı", kind: .ok) }
    }

    private var connectionCard: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Bağlantı").font(.headline)
            Picker("Ortam", selection: Binding(get: { bridge.settings.environment }, set: { bridge.setEnvironment($0) })) {
                ForEach(PaydaEnvironment.allCases) { Text($0.title).tag($0) }
            }
            .pickerStyle(.segmented)
            if let email = bridge.signedInEmail {
                HStack {
                    Label(email, systemImage: "person.crop.circle.badge.checkmark").font(.callout)
                    Spacer()
                    Button("Çıkış yap") { bridge.signOut() }
                }
            } else {
                HStack {
                    TextField("Payda e-postası", text: $email).textFieldStyle(.roundedBorder)
                    SecureField("Şifre", text: $password).textFieldStyle(.roundedBorder)
                    Button("Giriş yap") { Task { await bridge.signIn(email: email, password: password); password = "" } }
                        .buttonStyle(.borderedProminent).tint(.purple)
                        .disabled(email.isEmpty || password.isEmpty || bridge.busy)
                }
                Text("Şifre saklanmaz; yalnız Payda’nın verdiği oturum belirteci Anahtar Zinciri’nde tutulur.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .card()
    }

    private var projectCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Proje").font(.headline)
                Spacer()
                if bridge.config != nil {
                    Button { Task { await bridge.refreshConfig() } } label: {
                        Label("Yenile", systemImage: "arrow.clockwise")
                    }
                    .controlSize(.small)
                    .disabled(bridge.busy)
                    .help("Payda’daki yenilikler kendiliğinden gelir (sohbet açıkken 20 sn içinde); hemen istersen bas")
                }
            }
            if bridge.projects.isEmpty {
                Text("Üyesi olduğun proje bulunamadı.").foregroundStyle(.secondary)
            } else {
                Picker("Proje", selection: Binding(get: { bridge.settings.projectID ?? "" }, set: { bridge.selectProject($0) })) {
                    if bridge.settings.projectID == nil { Text("Seç").tag("") }
                    ForEach(bridge.projects, id: \.id) { Text($0.name).tag($0.id) }
                }
            }
            if let config = bridge.config {
                Text("Hesaplar: \(config.accounts.joined(separator: ", "))  ·  Bankalar: \(config.banks.joined(separator: ", "))")
                    .font(.caption).foregroundStyle(.secondary)
                Text("Fiyat listeleri: \(config.priceListTitles.isEmpty ? "tanımlı değil (yalnız “Göstermedim”)" : config.priceListTitles.joined(separator: ", "))")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .card()
    }

    private var mappingCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Hangi sohbet hangi hesap").font(.headline)
                Spacer()
                Menu("Eşleme ekle") {
                    ForEach(bridge.chatApps.sorted(by: { $0.value < $1.value }), id: \.key) { id, name in
                        Button(name) {
                            bridge.settings.mappings.append(PaydaAccountMapping(bundleID: id, appName: name, titleContains: "",
                                                                                account: bridge.config?.accounts.first ?? ""))
                        }
                    }
                }
                .fixedSize()
            }
            if bridge.settings.mappings.isEmpty {
                Text("Örnek: “WhatsApp → Lara”. Ferdium gibi çok hesaplı uygulamalarda pencere başlığındaki servis adıyla ayırabilirsin.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            ForEach($bridge.settings.mappings) { $mapping in
                HStack {
                    Text(mapping.appName).frame(width: 120, alignment: .leading)
                    TextField("Pencere başlığında geçen (isteğe bağlı)", text: $mapping.titleContains).textFieldStyle(.roundedBorder)
                    Image(systemName: "arrow.right").foregroundStyle(.secondary)
                    Picker("", selection: $mapping.account) {
                        ForEach(bridge.config?.accounts ?? [], id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden().frame(width: 140)
                    Button { bridge.settings.mappings.removeAll { $0.id == mapping.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.plain).accessibilityLabel("Eşlemeyi sil")
                }
            }
            paydaOptionsMirror
            Toggle("Müşteri kartını göster", isOn: $bridge.settings.showCustomerCard).toggleStyle(.switch)
            HStack(spacing: 8) {
                Text("Kart, ekranın köşesinde durur ve sohbetten çıkınca da kalır. Üstündeki çizgiden sürükleyerek taşı (köşeye yaklaşınca oturur, yeri hatırlanır); × o sohbet için gizler.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
                if bridge.settings.cardPlacement != nil {
                    Button("Sağ üst köşeye al") { bridge.settings.cardPlacement = nil }.controlSize(.small)
                }
            }
            Toggle("Sohbet listesinde işaretler", isOn: Binding(
                get: { bridge.settings.listBadgesEnabled }, set: { bridge.settings.showListBadges = $0 })).toggleStyle(.switch)
            Text("Yeşil Müşteri · N (alımı var) · Turuncu Boş yapıyor (görüşüldü, almadı) · Kırmızı ENGELLE / Engelli · Mavi Yeni (Payda’da kaydı yok) · Mor ✎ bugün yazıştın ama Payda’ya girilmedi.")
                .font(.caption).foregroundStyle(.secondary)
            Toggle("Yazdıklarımdan banka, fiyat ve fiyat listesini algıla", isOn: $bridge.settings.collectHints).toggleStyle(.switch)
        }
        .card()
    }

    /// Formdaki seçenekler Payda'nın aynası: burada yalnız gösterilir, değiştirmek Payda → Ayarlar'dan (sahip 2026-12-07).
    @ViewBuilder private var paydaOptionsMirror: some View {
        if let config = bridge.config {
            VStack(alignment: .leading, spacing: 5) {
                Text("Formdaki seçenekler Payda’dan gelir").font(.callout.weight(.semibold))
                mirrorLine("Aldı · ne aldı", bridge.saleOptions)
                mirrorLine("Almadı · ne istedi", bridge.touchOptions.map(\.label))
                mirrorLine("Banka", ["Görmedi"] + config.banks)
                mirrorLine("Fiyat listesi", [PaydaProjectConfig.notShown] + config.priceListTitles)
                mirrorLine("Üslup (satışta)", config.tones)
                Text("Değiştirmek için Payda → Ayarlar. Gözcü ayrı liste tutmaz; Payda’da olmayan seçenek göstermez.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private func mirrorLine(_ title: String, _ values: [String]) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(.secondary).frame(width: 118, alignment: .leading)
            Text(values.isEmpty ? "Payda’da tanımlı değil" : values.joined(separator: " · "))
                .font(.caption).foregroundStyle(values.isEmpty ? Color.orange : Color.primary)
                .fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
        }
    }

    private var liveCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Şu an").font(.headline)
            if let chat = bridge.currentChat {
                Text("\(chat.appName)\(chat.accountKey.isEmpty ? "" : " · \(chat.accountKey)") · \(chat.phone ?? chat.chatName ?? chat.unreadTitle) · hesap: \(bridge.account(for: chat) ?? "eşlenmedi")")
                    .font(.callout)
                HStack {
                    Text("Bu sohbet penceresini eşle:").font(.caption).foregroundStyle(.secondary)
                    Picker("", selection: $mapAccount) {
                        Text("Hesap seç").tag("")
                        ForEach(bridge.config?.accounts ?? [], id: \.self) { Text($0).tag($0) }
                    }
                    .labelsHidden().frame(width: 150)
                    Button("Eşle") { bridge.mapCurrentChat(to: mapAccount) }.disabled(mapAccount.isEmpty)
                }
            } else {
                Text("Öne bir sohbet uygulaması gelince burada görünür.").foregroundStyle(.secondary)
            }
            if let rates = bridge.rates {
                Text("Kur (\(rates.source)): " + ["CHF", "EUR", "USD"].compactMap { c in rates.rates[c].map { "1 \(c) = \($0.formatted(.number.precision(.fractionLength(2)))) TL" } }.joined(separator: " · "))
                    .font(.caption).foregroundStyle(.secondary)
            }
            Button { openForm(.touch) } label: { Label("Kayıt formu (görüşme · tutar girilirse satış)", systemImage: "square.and.pencil") }
        }
        .card()
    }

    // MARK: - Ortak hazır metinler → Hazır Yanıtlar

    private var snippetsCard: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Payda hazır metinleri").font(.headline)
                Spacer()
                Text("\(bridge.snippets.count) metin").font(.caption).foregroundStyle(.secondary)
            }
            Text("Sohbette banka adı ya da fiyat yazınca kart ilgili metni “Kopyala” düğmesiyle gösterir. Hazır Yanıtlar kullanmak isteyen, metni buradan kısayolla ekler — kısayol zorunlu, Gözcü önerir.")
                .font(.caption).foregroundStyle(.secondary)
            PaydaSnippetImportView(bridge: bridge, replies: replies, compact: true)
        }
        .card()
    }

    // MARK: - Hatırlatmalar, gün sonu, canlı yenileme

    private var remindersCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Hatırlatmalar ve bildirimler").font(.headline)
            Toggle("Ekip kaydedince kartı ve listeyi kendiliğinden tazele", isOn: Binding(
                get: { bridge.settings.liveRefreshOn }, set: { bridge.settings.liveRefreshEnabled = $0 })).toggleStyle(.switch)
            if let last = bridge.lastLiveRefresh {
                Text("Son ekip kaydı algılandı: \(last.formatted(.relative(presentation: .named)))").font(.caption).foregroundStyle(.secondary)
            }
            HStack {
                Toggle("Gün sonu “doldurulmadı” hatırlatması", isOn: Binding(
                    get: { bridge.settings.endOfDayOn }, set: { bridge.settings.endOfDayEnabled = $0 })).toggleStyle(.switch)
                Spacer()
                DatePicker("", selection: endOfDayBinding, displayedComponents: .hourAndMinute)
                    .labelsHidden().frame(width: 90).disabled(!bridge.settings.endOfDayOn)
            }
            Text(bridge.unfilledPhones.isEmpty
                 ? "Bugün yazıştığın sohbetlerin hepsi Payda’da."
                 : "Bugün Payda’ya girilmemiş: \(bridge.unfilledPhones.map { PaydaPhone.mask($0) }.joined(separator: ", "))")
                .font(.caption).foregroundStyle(bridge.unfilledPhones.isEmpty ? Color.secondary : Color.purple)
            Text("Sayaç yalnız bu Mac’te, yalnız senin yazıştığın sohbetleri sayar; ortaklara ya da ekibe bir şey gitmez. Günde en çok bir bildirim.")
                .font(.caption2).foregroundStyle(.tertiary)
            Divider()
            if bridge.reminders.isEmpty {
                Text("Açık hatırlatman yok. Karttaki ⏰ düğmesiyle eklenir; vakti gelince yalnız sana bildirim gelir.")
                    .font(.caption).foregroundStyle(.secondary)
            } else {
                ForEach(bridge.reminders) { reminder in
                    HStack {
                        Image(systemName: reminder.dueDate <= Date() ? "alarm.waves.left.and.right.fill" : "alarm")
                            .foregroundStyle(reminder.dueDate <= Date() ? .red : .orange)
                        Text(reminder.note).font(.callout)
                        Text([reminder.account.isEmpty ? nil : reminder.account,
                              reminder.phone.isEmpty ? nil : PaydaPhone.mask(reminder.phone)].compactMap { $0 }.joined(separator: " · "))
                            .font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Text(reminder.dueDate.formatted(date: .abbreviated, time: .shortened)).font(.caption.monospacedDigit())
                        Button { Task { await bridge.completeReminder(reminder.id) } } label: { Image(systemName: "checkmark.circle") }
                            .buttonStyle(.plain).foregroundStyle(.green).help("Tamamlandı")
                    }
                }
            }
            if !bridge.notifier.available {
                Text("Bildirimler yalnız kurulu Gözcü.app’te çalışır.").font(.caption2).foregroundStyle(.orange)
            }
        }
        .card()
    }

    private var endOfDayBinding: Binding<Date> {
        Binding(get: {
            let time = bridge.settings.endOfDayTime
            return Calendar.current.date(bySettingHour: time.hour, minute: time.minute, second: 0, of: Date()) ?? Date()
        }, set: { date in
            let parts = Calendar.current.dateComponents([.hour, .minute], from: date)
            bridge.settings.endOfDayMinutes = (parts.hour ?? 23) * 60 + (parts.minute ?? 30)
        })
    }

    // MARK: - Ses

    private var voiceCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Sesli mesaj").font(.headline)
                Spacer()
                Button { openVoice() } label: { Label("Ses üret…", systemImage: "waveform") }
                    .buttonStyle(.borderedProminent).tint(.purple)
            }
            Text("Yazdığın metni açık sohbetin hesabına ait sesle söyletir; dosya ~/Music/Gözcü Ses klasörüne kaydedilir ve panoya kopyalanır. Sesler Payda → Ayarlar → Ses’te tanımlanır (takma ad).")
                .font(.caption).foregroundStyle(.secondary)
            if let aliases = bridge.voiceAliases {
                if aliases.isEmpty {
                    Text(bridge.voiceStatus.isEmpty ? "Payda’da tanımlı ses yok." : bridge.voiceStatus).font(.caption).foregroundStyle(.orange)
                } else {
                    Text("Payda’daki sesler: \(aliases.joined(separator: ", "))").font(.caption).foregroundStyle(.secondary)
                    ForEach(bridge.config?.accounts ?? [], id: \.self) { account in
                        HStack {
                            Text(account).frame(width: 140, alignment: .leading)
                            Image(systemName: "arrow.right").foregroundStyle(.secondary)
                            Picker("", selection: Binding(get: { bridge.settings.voiceOverrides?[account] ?? "" }, set: { picked in
                                var overrides = bridge.settings.voiceOverrides ?? [:]
                                overrides[account] = picked.isEmpty ? nil : picked
                                bridge.settings.voiceOverrides = overrides.isEmpty ? nil : overrides
                            })) {
                                Text("Otomatik: \(bridge.voiceAlias(for: account) ?? "eşleşme yok")").tag("")
                                ForEach(aliases, id: \.self) { Text($0).tag($0) }
                            }
                            .labelsHidden().frame(width: 240)
                        }
                    }
                }
            } else {
                Button("Payda’daki sesleri getir") { Task { await bridge.loadVoices() } }
            }
        }
        .card()
        .task { if bridge.voiceAliases == nil { await bridge.loadVoices() } }
    }
}
