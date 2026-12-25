import AppKit
import GozcuCore

/// `Gozcu --payda-sinama <tohum.json>`: Payda istemcisini YALNIZ yerel emülatöre karşı uçtan uca sınar.
/// Canlı Payda'ya hiçbir koşulda bağlanmaz (ortam sabit `.emulator`).
@MainActor
enum PaydaLiveCheck {
    static func run(seedPath: String) async -> Int32 {
        var failures = 0
        func check(_ ok: Bool, _ what: String) {
            print(ok ? "  ✓ \(what)" : "  ✗ \(what)")
            if !ok { failures += 1 }
        }
        guard let data = FileManager.default.contents(atPath: seedPath),
              let seed = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any],
              let email = seed["email"] as? String, let password = seed["password"] as? String,
              let pid = seed["pid"] as? String else { print("tohum.json okunamadı"); return 2 }
        PaydaKeychain.delete(account: PaydaEnvironment.emulator.rawValue)
        let client = PaydaClient(environment: .emulator)
        print("• giriş ve proje")
        do {
            try await client.signIn(email: email, password: "yanlis-sifre")
            check(false, "OLUMSUZ: yanlış şifre reddedilmeli")
        } catch { check(error.localizedDescription == "E-posta ya da şifre yanlış.", "OLUMSUZ: yanlış şifre → “\(error.localizedDescription)”") }
        do {
            try await client.signIn(email: email, password: password)
            check(await client.signedInEmail == email, "giriş yapıldı (\(email))")
            let projects = try await client.projects()
            check(projects.contains { $0.id == pid }, "projelerim listesinde tohum projesi var (\(projects.map(\.name).joined(separator: ", ")))")
            let (config, threshold) = try await client.project(pid)
            check(config.accounts == ["Lara", "Mia"] && config.banks == ["Ziraat", "Akbank"], "hesaplar \(config.accounts), bankalar \(config.banks)")
            check(config.priceListTitles == ["Fiyat listesi 2026"] && threshold == 4, "fiyat listesi \(config.priceListTitles), ENGELLE eşiği \(threshold)")

            print("• müşteri kartı")
            let before = try await client.customer(pid, phone: "+41 79 123 45 67")
            check(before != nil, "+41 79 123 45 67 kartı bulundu (belge \(before?.phone ?? "-"))")
            check(before?.count == 1 && before?.purchases.first?.currency == "CHF", "1 alım, 55 CHF (\(before?.count ?? -1) alım)")
            check(before?.touches.first?.account == "Mia" && before?.noPurchaseRisk(threshold: threshold).warn == false, "Mia görüşmesi okundu; alımı olduğu için uyarı yok")
            let unknown = try await client.customer(pid, phone: "+41 70 000 00 00")
            check(unknown == nil, "kartı olmayan numara → yeni müşteri")

            print("• sohbetten taslak → satış (CHF, canlı kur)")
            var tracker = ChatContextTracker()
            let chat = "+41791234567"
            tracker.record(reply: "Fiyat listesi 2026", content: "6 videos und 10 bilder 50.-\n12 videos und 25 bilder 70.-", conversation: chat)
            tracker.record(typed: "ok 70.- auf akbank bitte", conversation: chat)
            let draft = SaleDraftBuilder.build(phone: chat, context: tracker.context(for: chat), project: config, mappedAccount: "Mia", lastTone: nil)
            check(draft.bank?.value == "Akbank" && draft.amount?.value == "70" && draft.currency?.value == "CHF"
                  && draft.category?.value == "Video" && draft.priceList.value == "Fiyat listesi 2026" && draft.missing(for: config).isEmpty,
                  "taslak: Mia · Akbank · 70 CHF · Video · Fiyat listesi 2026 (eksik yok)")
            guard let rates = await PaydaRates.fetch(), let rate = rates.rates["CHF"] else {
                check(false, "canlı kur alınamadı"); return 1
            }
            check(rate > 10 && rate < 200, "canlı kur: 1 CHF = \(String(format: "%.2f", rate)) TL (\(rates.source))")
            let txnID = UUID().uuidString
            let sale: [String: Any] = ["acc": "Mia", "amount": 70.0, "cur": "CHF", "rateTry": rate, "chfTry": rate,
                                       "name": "Video · Mia", "platform": "Akbank", "customerPhone": chat, "cat": "Video",
                                       "tone": config.tones.first ?? "Samimi", "note": "Gözcü sınaması", "fiyatListesi": "Fiyat listesi 2026"]
            let first = try await client.call("addTxn", data: ["pid": pid, "type": "sale", "clientTxnId": txnID, "data": sale]) as? [String: Any]
            check((first?["id"] as? String)?.isEmpty == false, "satış yazıldı (id \(first?["id"] as? String ?? "-"))")
            let second = try await client.call("addTxn", data: ["pid": pid, "type": "sale", "clientTxnId": txnID, "data": sale]) as? [String: Any]
            check(second?["duplicate"] as? Bool == true && second?["id"] as? String == first?["id"] as? String, "aynı form ikinci kez → çift kayıt YOK (duplicate)")
            let after = try await client.customer(pid, phone: chat)
            let newest = after?.purchases.max { $0.atMs < $1.atMs }
            check(after?.count == 2, "kart güncellendi: 2 alım")
            check(newest?.account == "Mia" && newest?.bank == "Akbank" && newest?.amount == 70 && abs((newest?.amountTry ?? 0) - 70 * rate) < 1,
                  "satır: Mia · Akbank · 70 CHF = \(String(format: "%.0f", newest?.amountTry ?? 0)) TL (kur doğru mühürlendi)")

            print("• olumsuz yollar")
            var badSale = sale
            badSale["platform"] = ""
            do { _ = try await client.call("addTxn", data: ["pid": pid, "type": "sale", "clientTxnId": UUID().uuidString, "data": badSale]); check(false, "bankasız satış reddedilmeli") }
            catch { check(error.localizedDescription.contains("banka seçilmelidir"), "bankasız satış → “\(error.localizedDescription)”") }

            print("• görüşme kaydı")
            let touchPhone = "+41790000002"
            _ = try await client.call("logTouch", data: ["pid": pid, "phone": touchPhone, "acc": "Lara", "want": "Video · 50 CHF",
                                                         "outcome": "refused", "bankSeen": true, "bank": "Ziraat", "fiyatListesi": "Göstermedim"])
            _ = try await client.call("logTouch", data: ["pid": pid, "phone": touchPhone, "acc": "Mia", "wantKod": "video", "want": "video",
                                                         "outcome": "nofollow", "bankSeen": false, "bank": "", "fiyatListesi": "Göstermedim"])
            let touched = try await client.customer(pid, phone: touchPhone)
            check(touched?.touches.contains { $0.account == "Mia" && $0.outcome == "nofollow" && $0.want == "video" } == true,
                  "Gözcü formunun görüşmesi (talep kodu “video”, banka görmedi, dönmedi) kabul edildi")
            check(touched?.noPurchaseRisk(threshold: 2).warn == true && touched?.noPurchaseRisk(threshold: 2).accounts == ["Lara", "Mia"],
                  "2 hesapta almadı → eşik 2 iken ENGELLE önerisi (Payda kuralı)")
            check(touched?.touches.first?.account == "Lara" && touched?.touches.first?.want == "Video · 50 CHF", "görüşme kartta: Lara · “Video · 50 CHF”")
            do { _ = try await client.call("logTouch", data: ["pid": pid, "phone": touchPhone, "acc": "Lara", "want": "", "fiyatListesi": "Göstermedim"]); check(false, "isteksiz görüşme reddedilmeli") }
            catch { check(error.localizedDescription.contains("ne istediğini"), "OLUMSUZ: istek boş → “\(error.localizedDescription)”") }

            print("• Telegram müşterisi (numarasız, kullanıcı adıyla)")
            let telegram = PaydaPhone.normalizeTyped("https://t.me/GozcuSinama_1")
            check(try await client.customer(pid, phone: telegram) == nil, "kartı olmayan kullanıcı adı → yeni müşteri")
            _ = try await client.call("logTouch", data: ["pid": pid, "phone": telegram, "acc": "Lara", "want": "Video", "outcome": "refused",
                                                         "bankSeen": false, "bank": "", "fiyatListesi": "Göstermedim"])
            var telegramSale = sale
            telegramSale["customerPhone"] = telegram
            _ = try await client.call("addTxn", data: ["pid": pid, "type": "sale", "clientTxnId": UUID().uuidString, "data": telegramSale])
            let telegramCard = try await client.customer(pid, phone: "@gozcusinama_1")
            check(telegramCard?.count == 1 && telegramCard?.touches.count == 1, "görüşme ve satış aynı @kullanıcı kartında (büyük/küçük harf fark etmez)")
            _ = try await client.call("blockCustomer", data: ["pid": pid, "phone": telegram, "op": "block", "fraud": true, "note": PaydaFraud.note("sınama")])
            check(try await client.customer(pid, phone: telegram)?.fraud == true, "kullanıcı adı Dolandırıcı olarak işaretlendi")
            do {
                _ = try await client.call("logTouch", data: ["pid": pid, "phone": "@a!", "acc": "Lara", "want": "Video", "outcome": "refused",
                                                             "bankSeen": false, "bank": "", "fiyatListesi": "Göstermedim"])
                check(false, "geçersiz kullanıcı adı reddedilmeli")
            } catch { check(true, "OLUMSUZ: geçersiz kullanıcı adı → “\(error.localizedDescription)”") }
            await integrations(client: client, pid: pid, check: check)
        } catch {
            check(false, "beklenmeyen hata: \(error.localizedDescription)")
        }
        await client.signOut()
        print(failures == 0 ? "PAYDA SINAMASI GEÇTİ" : "PAYDA SINAMASI KALDI: \(failures) hata")
        return failures == 0 ? 0 : 1
    }

    /// Kart ekleri: ortak metinler, canlı yenileme, hatırlatma, doldurulmadı sayacı, görüşme varsayılanları, ses.
    /// Köprünün KENDİ yöntemleriyle (arayüzün çağırdığı yol) sınanır; önizleme köprüsü ayarlara yazmaz.
    static func integrations(client: PaydaClient, pid: String, check: (Bool, String) -> Void) async {
        let bridge = PaydaBridge(preview: true)
        bridge.client = client
        await bridge.refreshSession()
        for _ in 0..<40 where !bridge.isReady { try? await Task.sleep(for: .milliseconds(100)) }
        check(bridge.isReady && bridge.settings.projectID == pid, "köprü emülatöre bağlandı, tek proje kendiliğinden seçildi")
        guard let config = bridge.config else { return }

        print("• ortak hazır metinler (kartta kopyala)")
        await bridge.refreshSnippets(pid)
        check(bridge.snippetsAllowed && bridge.snippets.map(\.title).sorted() == ["Akbank IBAN", "Fiyat listesi 2026", "Ziraat IBAN"],
              "Payda metinleri okundu: \(bridge.snippets.map(\.title).sorted().joined(separator: ", "))")
        print("• Payda'da yapılan değişiklik yeniden başlatmadan gelir")
        var changes = 0
        bridge.onSnippetsChanged = { _ in changes += 1 }
        bridge.snippets = [PaydaSnippet(category: "Banka Bilgileri", title: "Ziraat IBAN", body: "eski")]
        bridge.loadPreview(config: PaydaProjectConfig(id: config.id, name: config.name, accounts: ["Lara"], banks: ["Eski banka"], saleCategories: [],
                                                      tones: [], priceListTitles: []),
                           chat: ChatIdentity(bundleID: "x", appName: "x", windowTitle: "", phone: nil, chatName: nil), typed: "", reply: ("", ""))
        bridge.lastConfigFetch = Date().addingTimeInterval(-600)
        bridge.lastSnippetFetch = bridge.lastConfigFetch
        bridge.syncNow()
        for _ in 0..<50 where bridge.config != config || changes == 0 { try? await Task.sleep(for: .milliseconds(100)) }
        check(bridge.config == config && bridge.snippets.count == 3 && changes == 1, "eski hesap/banka/metin yerine Payda'daki güncel hâli geldi")

        print("• Telegram kişi hafızası")
        let web = ChatIdentity(bundleID: "org.ferdium.ferdium-app", appName: "Ferdium", windowTitle: "Ferdium - Telegram - x", phone: "@AliVeli",
                               chatName: nil, peerID: "42", isTelegram: true)
        bridge.applyChatRead(web)
        func unread(_ peer: String?, name: String?) -> ChatIdentity {
            ChatIdentity(bundleID: peer == nil ? TelegramReader.bundleID : web.bundleID, appName: "x", windowTitle: web.windowTitle, phone: nil,
                         chatName: name, peerID: peer, isTelegram: true)
        }
        bridge.applyChatRead(unread("42", name: nil))
        check(bridge.currentChat?.phone == "@AliVeli" && bridge.currentChat?.fromMemory == true, "profil kapanınca kullanıcı adı kişi kimliğinden hatırlandı")
        bridge.applyChatRead(unread("43", name: nil))
        check(bridge.currentChat?.phone == nil, "OLUMSUZ: başka kişiye yapışmadı")
        bridge.applyChatRead(unread(nil, name: "Anna"))
        bridge.applyChatRead(ChatIdentity(bundleID: TelegramReader.bundleID, appName: "x", windowTitle: "", phone: "@anna_one", chatName: nil, isTelegram: true),
                             profileNames: ["Anna", "çevrimiçi"])
        bridge.applyChatRead(unread(nil, name: "Anna"))
        check(bridge.currentChat?.phone == "@anna_one", "Telegram uygulamasında profilden okunan ad sohbete bağlandı")
        bridge.applyChatRead(ChatIdentity(bundleID: TelegramReader.bundleID, appName: "x", windowTitle: "", phone: "@anna_two", chatName: "Anna", isTelegram: true))
        bridge.applyChatRead(unread(nil, name: "Anna"))
        check(bridge.currentChat?.phone == nil, "aynı görünen adlı ikinci kişi çıkınca ad kimseye bağlanmadı")

        let chatPhone = "+41790000003"
        let chat = ChatIdentity(bundleID: "org.ferdium.ferdium-app", appName: "Ferdium", windowTitle: "Ferdium - Mia - WhatsApp",
                                phone: chatPhone, chatName: nil)
        bridge.loadPreview(config: config, chat: chat, typed: "hallo, zahlung bitte auf akbank", reply: ("", ""))
        bridge.updateSuggestions()
        check(bridge.snippetSuggestions.first?.title == "Akbank IBAN", "sohbette “akbank” yazıldı → kartta Akbank IBAN önerisi")
        // Kullanıcının panosu sınamadan sonra eski hâline döner.
        let savedClipboard = NSPasteboard.general.pasteboardItems?.map { item -> NSPasteboardItem in
            let copy = NSPasteboardItem()
            for type in item.types { if let data = item.data(forType: type) { copy.setData(data, forType: type) } }
            return copy
        } ?? []
        bridge.copy(bridge.snippetSuggestions[0])
        check(NSPasteboard.general.string(forType: .string)?.hasPrefix("Akbank · TR11") == true, "Kopyala → metin panoda")
        NSPasteboard.general.clearContents()
        if !savedClipboard.isEmpty { NSPasteboard.general.writeObjects(savedClipboard) }

        print("• Hazır Yanıtlar'a aktarma (zorunlu kısayol; geçici kitaplık)")
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-sinama-\(UUID().uuidString)")
        try? FileManager.default.createDirectory(at: temp, withIntermediateDirectories: true)
        let replies = ReadyReplies(url: temp.appendingPathComponent("yanitlar.json"), legacyURL: temp.appendingPathComponent("yok.json"))
        let ziraat = bridge.snippets.first { $0.title == "Ziraat IBAN" }!
        let empty = replies.importReplies([(ziraat.title, "", ziraat.body)])
        check(empty == [.emptyAbbreviation] && replies.replies.isEmpty, "OLUMSUZ: kısayolsuz aktarım reddedildi, hiçbir şey eklenmedi")
        let ok = replies.importReplies(bridge.snippets.map { ($0.displayTitle, ReadyReplyShortcut.suggest(for: $0.displayTitle, existing: []), $0.body) })
        check(ok.allSatisfy { $0 == nil } && replies.replies.count == 3, "3 metin önerilen kısayollarla eklendi: \(replies.replies.map(\.abbreviation).sorted().joined(separator: " "))")
        check(replies.existing(content: ziraat.body) != nil, "aynı metin ikinci kez aktarılmaz (Ekli olarak görünür)")
        let clash = replies.importReplies([("Başka", "/ziraat", "başka metin")])
        check(clash.first.map { if case .duplicate = $0 { return true } else { return false } } == true && replies.replies.count == 3,
              "OLUMSUZ: çakışan kısayol reddedildi")
        try? FileManager.default.removeItem(at: temp)

        print("• canlı yenileme (ekip kaydı → kart ve liste)")
        await bridge.refreshChangedCustomers(pid)
        check(bridge.customerCursor != nil, "başlangıç imleci alındı")
        let key = PaydaPhone.canonical(chatPhone)
        bridge.listEntries[key] = PaydaBridge.ListEntry(status: .new, lastRecordMs: nil, fetchedAt: Date())
        bridge.loadCustomer(force: true)
        for _ in 0..<30 where bridge.customer == .loading || bridge.customer == .idle { try? await Task.sleep(for: .milliseconds(100)) }
        check(bridge.customer == .notFound, "açık sohbet henüz yeni müşteri")
        // Ekip arkadaşının kaydı gibi: köprü dışından, doğrudan Payda'ya.
        _ = try? await client.call("logTouch", data: ["pid": pid, "phone": chatPhone, "acc": "Lara", "want": "Cam istiyor",
                                                      "wantKod": "goruntulu", "outcome": "refused", "bankSeen": false, "bank": "",
                                                      "fiyatListesi": "Göstermedim"])
        await bridge.refreshChangedCustomers(pid)
        check(bridge.listEntries[key] == nil && bridge.lastLiveRefresh != nil, "değişen kart algılandı, liste işareti yeniden okunacak")
        for _ in 0..<30 { if case .found = bridge.customer { break }; try? await Task.sleep(for: .milliseconds(100)) }
        if case .found(let card) = bridge.customer {
            check(card.touches.contains { $0.account == "Lara" && $0.want == "Cam istiyor" }, "açık kart kendiliğinden tazelendi (Lara · Cam istiyor)")
        } else { check(false, "açık kart tazelenmedi: \(bridge.customer)") }
        await bridge.refreshChangedCustomers(pid)
        check(bridge.lastLiveRefresh != nil, "değişiklik yokken ikinci tur sessiz")

        print("• görüşme varsayılanları (Belirtmedi · Görmedi · Göstermedim)")
        let quiet = "+41790000004"
        let saved = await bridge.submitTouch(phone: quiet, account: "Mia", wantCode: "", want: PaydaFormView.unspecifiedWant,
                                             outcome: "refused", bank: "yok", priceList: PaydaProjectConfig.notShown)
        let quietCard = try? await client.customer(pid, phone: quiet)
        check(saved && quietCard?.touches.first?.want == "Belirtmedi" && quietCard?.touches.first?.outcome == "refused",
              "hiçbir şey seçmeden görüşme kaydı Payda'ya geçti (istek “Belirtmedi”, almadı)")

        print("• hatırlatma (yalnız ekleyene)")
        let added = await bridge.addReminder(due: Date().addingTimeInterval(-5), note: "Gözcü sınaması: tekrar yaz")
        check(added && bridge.reminders.contains { $0.note == "Gözcü sınaması: tekrar yaz" }, "hatırlatma Payda'ya yazıldı ve kendi listemde")
        check(bridge.currentReminders.count == 1 && bridge.currentReminders[0].account == "Mia", "açık sohbetin kartında görünüyor (hesap Mia)")
        bridge.notifyDueReminders()
        check(bridge.notifiedReminders.contains(bridge.currentReminders[0].id), "vakti geçen hatırlatma bildirime düştü (bir kez)")
        let rid = bridge.currentReminders[0].id
        await bridge.completeReminder(rid)
        let open = (try? await client.myReminders(pid)) ?? []
        check(!open.contains { $0.id == rid }, "Tamamlandı → Payda'da kapandı")

        print("• doldurulmadı sayacı")
        bridge.noteActivity(phone: "+41790000005")   // yazıştı, kaydı yok
        bridge.noteActivity(phone: quiet)            // yazıştı, bugün kaydı var
        for _ in 0..<40 {
            bridge.updateUnfilled()
            if bridge.listEntries[PaydaPhone.canonical(quiet)] != nil, bridge.listEntries["41790000005"] != nil { break }
            try? await Task.sleep(for: .milliseconds(150))
        }
        bridge.updateUnfilled()
        check(bridge.unfilledPhones == ["41790000005"], "yalnız kaydı olmayan sohbet sayıldı (\(bridge.unfilledPhones.count))")

        print("• geçmiş: hangi hesap, hangi banka")
        if let seeded = try? await client.customer(pid, phone: "+41791234567") {
            let lines = seeded.history()
            check(lines.contains { $0.kind == .purchase && $0.account == "Lara" && $0.bankText == "Ziraat" && $0.detail == "55 CHF" },
                  "alım satırı: Lara · Ziraat · 55 CHF")
            check(lines.contains { $0.kind == .touch && $0.account == "Mia" && $0.bankText == "Akbank" && $0.detail.hasPrefix("Almadı") },
                  "görüşme satırı: Mia · gördüğü banka Akbank · Almadı")
        } else { check(false, "tohum müşterisi okunamadı") }

        print("• dolandırıcı (Payda blockCustomer fraud)")
        let rogue = "+41790000006"
        let marked = await bridge.setBlock(phone: rogue, block: true, fraud: true, note: "sahte dekont")
        let rogueCard = try? await client.customer(pid, phone: rogue)
        check(marked && rogueCard?.fraud == true && rogueCard?.blocked == true && rogueCard?.blockNote == "sahte dekont",
              "yeni numara DOLANDIRICI işaretlendi (engel + not)")
        check(PaydaListStatus.classify(exists: rogueCard != nil, count: 0, purchaseCount: 0, touches: [],
                                       blocked: rogueCard?.blocked ?? false, fraud: rogueCard?.fraud ?? false, threshold: 4) == .fraud,
              "liste işareti: DOLANDIRICI")
        let plain = "+41790000007"
        let blockedOnly = await bridge.setBlock(phone: plain, block: true, fraud: false, note: "taciz")
        let plainBefore = try? await client.customer(pid, phone: plain)
        check(blockedOnly && plainBefore?.blocked == true && plainBefore?.fraud == false, "düz engel dolandırıcı sayılmadı")
        let upgraded = await bridge.setBlock(phone: plain, block: true, fraud: true, note: "para gelmedi")
        let plainAfter = try? await client.customer(pid, phone: plain)
        check(upgraded && plainAfter?.fraud == true && plainAfter?.blockNote == "para gelmedi",
              "engelli numara dolandırıcıya yükseldi; kart dolandırıcılık notunu gösterir")
        let cleared = await bridge.setBlock(phone: rogue, block: false, fraud: false, note: "")
        let clearedCard = try? await client.customer(pid, phone: rogue)
        check(cleared && clearedCard?.blocked == false && clearedCard?.fraud == false, "yönetici kaldırınca engel ve dolandırıcı birlikte kalktı")

        print("• tek dokunuş Cam istiyor (kart)")
        let camPhone = PaydaPhone.normalize(bridge.currentChat?.phone ?? "")
        let camBefore = (try? await client.customer(pid, phone: camPhone))?.touches.count ?? 0
        let camOK = await bridge.quickCam()
        let camCard = try? await client.customer(pid, phone: camPhone)
        let camTouch = camCard?.touches.max { $0.atMs < $1.atMs }
        check(camOK && (camCard?.touches.count ?? 0) == camBefore + 1 && camTouch?.outcome == "refused" && camTouch?.bankSeen == false
              && camTouch?.account == bridge.account(for: bridge.currentChat),
              "Cam istiyor tek dokunuşla Payda'ya geçti (Görmedi · Almadı · \(camTouch?.account ?? "-")) — istek “\(camTouch?.want ?? "-")”")

        print("• tek dokunuş Buluşma istiyor (kart; iç ayarlar Cam istiyor ile aynı)")
        let meetOK = await bridge.quickMeet()
        let meetCard = try? await client.customer(pid, phone: camPhone)
        let meetTouch = meetCard?.touches.max { $0.atMs < $1.atMs }
        check(meetOK && (meetCard?.touches.count ?? 0) == camBefore + 2 && meetTouch?.outcome == "refused" && meetTouch?.bankSeen == false
              && meetTouch?.want == PaydaCategories.quickWant(code: "bulusma") && meetTouch?.account == bridge.account(for: bridge.currentChat),
              "Buluşma istiyor tek dokunuşla Payda'ya geçti (Görmedi · Almadı · \(meetTouch?.account ?? "-")) — istek “\(meetTouch?.want ?? "-")”")

        print("• seslendirme (Payda sesUret → sahte sağlayıcı 127.0.0.1:5099)")
        await bridge.loadVoices()
        check(bridge.voiceAliases == [] && bridge.voiceStatus.contains("anahtar"), "anahtar yokken: “\(bridge.voiceStatus)”")
        do {
            _ = try await client.call("sesAnahtarYaz", data: ["pid": pid, "anahtar": "test-anahtar-0123456789"])
            _ = try await client.call("sesHaritaYaz", data: ["pid": pid, "liste": [["ad": "Sarah", "sesId": "abcdefghij0123456789"]]])
        } catch { check(false, "ses ayarı (yönetici) yazılamadı: \(error.localizedDescription)") }
        await bridge.loadVoices()
        check(bridge.voiceAliases == ["Sarah"], "Payda'daki ses: \(bridge.voiceAliases ?? [])")
        check(bridge.voiceAlias(for: "Mia") == "Sarah" && bridge.voiceAlias(for: "Lara") == "Sarah", "tek ses → her hesapta kendiliğinden seçildi")
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("gozcu-ses-\(UUID().uuidString)")
        PaydaBridge.voiceFolderOverride = folder
        let url = await bridge.generateVoice(text: "Hallo Schatz, ich bin gleich da", alias: "Sarah", account: "Mia")
        let bytes = url.flatMap { try? Data(contentsOf: $0) } ?? Data()
        check(url?.lastPathComponent.hasPrefix("Mia ") == true && url?.pathExtension == "mp3", "dosya: \(url?.lastPathComponent ?? "-")")
        check(bytes.starts(with: Data("ID3".utf8)) && bytes.count > 2000, "ses baytları sağlayıcıdan geldi (\(bytes.count) bayt)")
        let wrong = await bridge.generateVoice(text: "test", alias: "Yok Böyle", account: "Mia")
        check(wrong == nil && !bridge.voiceStatus.isEmpty, "OLUMSUZ: tanımsız ses → “\(bridge.voiceStatus)”")
        try? FileManager.default.removeItem(at: folder)
        PaydaBridge.voiceFolderOverride = nil

        print("• Payda'daki yenilik düğmesiz gelir (eşitleme turu)")
        await bridge.refreshConfig()
        await bridge.refreshSnippets(pid)
        bridge.message = ""
        do {
            // Payda web'den yapılmış gibi: köprü dışından.
            _ = try await client.call("setShared", data: ["pid": pid, "op": "addAccount", "payload": ["name": "Shirin"]])
            _ = try await client.call("setFinance", data: ["pid": pid, "op": "bankerAdd", "payload": ["name": "Papara", "pct": 2]])
            let notes = ["Bankalar": [["title": "Ziraat IBAN", "body": "Ziraat Bankası · TR99"], ["title": "Papara", "body": "Papara no 123"]]]
            _ = try await client.call("setShared", data: ["pid": pid, "op": "setSnippets", "payload": ["snippets": notes]])
        } catch { check(false, "Payda değişikliği yazılamadı: \(error.localizedDescription)") }
        bridge.syncNow()
        for _ in 0..<20 where bridge.syncing { try? await Task.sleep(for: .milliseconds(100)) }
        check(bridge.config?.accounts.contains("Shirin") == false, "OLUMSUZ: süresi dolmadan yeniden okunmadı (boşuna istek yok)")
        let old = Date().addingTimeInterval(-130)
        bridge.lastConfigFetch = old
        bridge.syncNow()
        for _ in 0..<50 where bridge.syncing { try? await Task.sleep(for: .milliseconds(100)) }
        check(bridge.config?.accounts.contains("Shirin") == true && bridge.config?.banks.contains("Papara") == true,
              "yeni hesap ve banka geldi: \(bridge.config?.accounts ?? []) · \(bridge.config?.banks ?? [])")
        check(bridge.message == "Payda’dan geldi: yeni hesap Shirin · yeni banka Papara", "ne değiştiği yazıldı: “\(bridge.message)”")
        let shirin = ChatIdentity(bundleID: "org.ferdium.ferdium-app", appName: "Ferdium", windowTitle: "Ferdium - Shirin - WhatsApp", phone: nil, chatName: nil)
        check(bridge.account(for: shirin) == "Shirin", "Ferdium’daki Shirin sohbeti yeni hesapla kendiliğinden eşleşti")
        bridge.lastSnippetFetch = old
        bridge.syncNow()
        for _ in 0..<50 where bridge.syncing { try? await Task.sleep(for: .milliseconds(100)) }
        check(bridge.snippets.first { $0.title == "Ziraat IBAN" }?.body.hasSuffix("TR99") == true && bridge.snippets.contains { $0.title == "Papara" },
              "değişen IBAN ve yeni not geldi: “\(bridge.message)”")
    }
}
