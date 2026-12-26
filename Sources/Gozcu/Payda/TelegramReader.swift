import ApplicationServices
import Foundation
import GozcuCore

/// Telegram'da açık kişiyi okur: Telegram uygulamasında sohbet başlığı ve açık profildeki "Kullanıcı adı" satırı;
/// Telegram Web'de (Ferdium) sayfanın adresi, kimlik yazıyorsa açık profildeki satır. Mesajlar okunmaz.
enum TelegramReader {
    static let bundleID = "ru.keepcoder.Telegram"

    struct NativeRead {
        var phone: String?
        var name: String?
        var names: Set<String> = []
        var chatOpen = false
        var trace = ""
    }

    /// Telegram uygulaması (13.3'te ölçüldü): sohbet başlığı pencerenin doğrudan çocuğu olan, üstte 40 pt'lik AXGroup'tur
    /// (açıklama = ad, değer = durum); profil satırı AXButton'dur (açıklama = etiket, değer = içerik).
    static func readNative(_ window: AXUIElement) -> NativeRead {
        var read = NativeRead()
        guard let windowFrame = ChatIdentityReader.frame(window) else { read.trace = "pencere çerçevesi yok"; return read }
        let children = ChatIdentityReader.array(window, kAXChildrenAttribute)
        if let header = children.first(where: { isHeader($0, in: windowFrame) }) {
            read.chatOpen = true
            let name = text(header, kAXDescriptionAttribute)
            if isGroupStatus(text(header, kAXValueAttribute)) {
                read.trace = "grup/kanal"
                return read
            }
            read.phone = PaydaPhone.detect(in: name)
            read.name = name
        }
        // Profil: "Kullanıcı adı" satırı. Yalnız bu etiketi taşıyan satır alınır.
        var queue = children.map { ($0, 0) }
        var visited = 0
        var username: String?
        let deadline = ContinuousClock.now.advanced(by: .milliseconds(150))
        while visited < queue.count, visited < 600, ContinuousClock.now < deadline {
            let (node, depth) = queue[visited]
            visited += 1
            let role = text(node, kAXRoleAttribute), label = text(node, kAXDescriptionAttribute), value = text(node, kAXValueAttribute)
            if role == kAXButtonRole, let found = TelegramWeb.username(label: label, value: value) { username = found }
            // Sohbet başlığı görünmüyorsa (profil sohbetin yerine açık) üstteki yazılar: profil kime ait?
            if read.name == nil, let frame = ChatIdentityReader.frame(node), frame.minY - windowFrame.minY < 320 {
                for short in [label, value] where !short.isEmpty && short.count <= 80 { read.names.insert(short) }
            }
            if depth < 6 { queue += ChatIdentityReader.array(node, kAXChildrenAttribute).map { ($0, depth + 1) } }
        }
        if let username { read.phone = username } else { read.names = [] }
        read.trace = "başlık \(read.name == nil ? "yok" : "var") · profil adı \(username == nil ? "yok" : "var") · \(visited) öğe"
        return read
    }

    private static func isHeader(_ node: AXUIElement, in window: CGRect) -> Bool {
        guard text(node, kAXRoleAttribute) == kAXGroupRole, !text(node, kAXDescriptionAttribute).isEmpty,
              let frame = ChatIdentityReader.frame(node) else { return false }
        return frame.minY - window.minY < 90 && (24...64).contains(frame.height) && frame.width > 80
    }

    /// "12 üye", "3.400 subscribers": kişi değil.
    static func isGroupStatus(_ status: String) -> Bool {
        status.range(of: #"\d.*(member|subscriber|üye|uye|abone|mitglied|abonnent|membre|abonné)"#, options: [.regularExpression, .caseInsensitive]) != nil
    }

    /// Telegram uygulamasının sohbet listesi: AXList içindeki AXButton'lar (açıklama = ad). Ad daha önce bir kullanıcı adına ya da
    /// numaraya bağlandıysa etiket çizilir; değer (son mesaj) okunmaz.
    static func nativeRows(_ window: AXUIElement, windowFrame: CGRect) -> [ChatListRow] {
        guard let list = ChatIdentityReader.array(window, kAXChildrenAttribute).first(where: {
            guard text($0, kAXRoleAttribute) == kAXListRole, let frame = ChatIdentityReader.frame($0) else { return false }
            return abs(frame.minX - windowFrame.minX) < 90
        }) else { return [] }
        let rows = ChatIdentityReader.array(list, kAXChildrenAttribute).prefix(400).compactMap { row -> (name: String, frame: CGRect)? in
            guard text(row, kAXRoleAttribute) == kAXButtonRole, let frame = ChatIdentityReader.frame(row), (50...100).contains(frame.height) else { return nil }
            return (text(row, kAXDescriptionAttribute), frame)
        }
        let unique = ChatListPerson.uniqueNames(rows.map(\.name))
        return rows.compactMap { row in
            // Üstte arama kutusu, altta sekme çubuğu listenin üstüne biner.
            guard unique.contains(row.name), row.frame.minY > windowFrame.minY + 90, row.frame.minY + 34 < windowFrame.maxY - 64 else { return nil }
            let chat = ChatIdentity(bundleID: bundleID, appName: "", windowTitle: "", phone: nil, chatName: row.name, isTelegram: true)
            return ChatListRow(phone: PaydaPhone.detect(in: row.name), frame: row.frame, time: nil, nameKey: chat.nameKey)
        }
    }

    // MARK: - Telegram Web

    /// Sohbet listesinin ekrandaki satırları; sayfa Telegram Web değilse nil. Satır "#kimlik" adresli bağlantıdır, mesajlar okunmaz.
    static func webRows(_ area: AXUIElement, bundleID: String, windowTitle: String) -> [ChatListRow]? {
        guard TelegramWeb(url: address(area)) != nil, let page = ChatIdentityReader.frame(area) else { return nil }
        let left = page.minX + page.width * 0.45
        var rows: [ChatListRow] = []
        var queue = [(area, 0)]
        var visited = 0
        let deadline = ContinuousClock.now.advanced(by: .milliseconds(250))
        while visited < queue.count, visited < 4_000, ContinuousClock.now < deadline {
            let (node, depth) = queue[visited]
            visited += 1
            let frame = ChatIdentityReader.frame(node)
            if let frame, frame.width > 0, frame.minX > left { continue }
            if let frame, text(node, kAXRoleAttribute) == "AXLink" {
                // Ekran dışına kaydırılan satırın yüksekliği kırpılır.
                guard (44...120).contains(frame.height), frame.width > 150, frame.midX < left + page.width * 0.1, frame.maxY <= page.maxY + 1,
                      let mark = TelegramListMark(url: address(node), classes: classes(node)) else { continue }
                let chat = ChatIdentity(bundleID: bundleID, appName: "", windowTitle: windowTitle, phone: nil, chatName: nil, peerID: mark.peerID, isTelegram: true)
                let time = clock(in: node, row: frame)
                // Saatin solunda okundu işareti durur (~20 pt).
                rows.append(ChatListRow(phone: mark.key, frame: frame, time: time?.text, nameKey: chat.nameKey, checked: mark.checked,
                                        badgeEnd: time.map { $0.minX - frame.minX - 22 }))
                continue
            }
            if depth < 40 { queue += ChatIdentityReader.array(node, kAXChildrenAttribute).map { ($0, depth + 1) } }
        }
        return rows
    }

    private static func classes(_ node: AXUIElement) -> [String] {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, "AXDOMClassList" as CFString, &value) == .success else { return [] }
        return value as? [String] ?? []
    }

    /// Satırın sağ üstündeki saat ("14:02"); bugünkü sohbeti gösterir.
    private static func clock(in row: AXUIElement, row rowFrame: CGRect) -> (text: String, minX: CGFloat)? {
        var stack = [(row, 0)]
        while let (node, depth) = stack.popLast() {
            if text(node, kAXRoleAttribute) == kAXStaticTextRole, let frame = ChatIdentityReader.frame(node),
               frame.midX > rowFrame.minX + rowFrame.width * 0.75, frame.midY < rowFrame.midY {
                if let time = TelegramListMark.clock(text(node, kAXValueAttribute)) { return (time, frame.minX) }
            }
            if depth < 8 { stack += ChatIdentityReader.array(node, kAXChildrenAttribute).map { ($0, depth + 1) } }
        }
        return nil
    }

    /// Aynı kişi için profil araması en çok 2 sn'de bir (tek okuma kuyruğundan çağrılır).
    nonisolated(unsafe) private static var scan: (peer: String, at: Date, username: String?) = ("", .distantPast, nil)
    /// Son okunan profil kimindi. Kullanıcı adı tektir: başka kimlikte aynı ad görünüyorsa ekrandaki profil öncekinindir.
    nonisolated(unsafe) private static var owner: (peer: String, username: String)?
    private static let lock = NSLock()

    /// Sayfa Telegram Web değilse nil. Grup/kanalda ya da sohbet seçili değilken alanlar boştur.
    static func readWeb(_ area: AXUIElement) -> TelegramWeb? {
        guard var web = TelegramWeb(url: address(area)) else { return nil }
        if web.isGroup { return TelegramWeb(username: nil, peerID: nil) }
        guard let peer = web.peerID else { return web }
        // K sürümü kullanıcı adı varsa adrese onu yazar: kimlik yazıyorsa ad yoktur, kişi Payda'da kimliğiyle bilinir.
        if TelegramWeb.isK(address(area)) {
            web.username = TelegramID.key(peer)
            return web
        }
        lock.lock()
        let last = scan
        let previous = owner
        lock.unlock()
        if last.peer == peer, last.username != nil || Date().timeIntervalSince(last.at) < 2 {
            web.username = last.username
            return web
        }
        var username = profileUsername(area)
        if let previous, previous.peer != peer, previous.username == username { username = nil }
        if username != nil {
            // Sohbet değişirken önceki kişinin profili kısa süre ekranda kalır ama adres yenisidir: canlandırma bitince
            // ad hâlâ aynıysa ve adres değişmediyse bu kişinindir.
            Thread.sleep(forTimeInterval: 0.6)
            if profileUsername(area) != username || TelegramWeb(url: address(area))?.peerID != peer { username = nil }
        }
        lock.lock()
        scan = (peer, Date(), username)
        if let username { owner = (peer, username) }
        lock.unlock()
        web.username = username
        return web
    }

    private static func address(_ area: AXUIElement) -> String? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(area, kAXURLAttribute as CFString, &value) == .success else { return nil }
        return (value as? URL)?.absoluteString ?? value as? String
    }

    /// Profil sağ sütundadır: yalnız sayfanın sağ yarısı. Satırın kendisi (rolsüz div) ağaçta görünmeyebilir; ad, "Kullanıcı adı"
    /// etiketiyle aynı hizada ve hemen üstünde/altında olandır. Mesajlardaki "@ad" bu hizada değildir.
    private static func profileUsername(_ area: AXUIElement) -> String? {
        guard let page = ChatIdentityReader.frame(area) else { return nil }
        var queue = [(area, 0)]
        var visited = 0
        var label: CGRect?
        var names: [(name: String, frame: CGRect)] = []
        let deadline = ContinuousClock.now.advanced(by: .milliseconds(200))
        while visited < queue.count, visited < 4_000, ContinuousClock.now < deadline {
            let (node, depth) = queue[visited]
            visited += 1
            let frame = ChatIdentityReader.frame(node)
            if let frame, frame.width > 0, frame.maxX < page.midX { continue }
            if let frame, text(node, kAXRoleAttribute) == kAXStaticTextRole {
                let value = text(node, kAXValueAttribute).trimmingCharacters(in: .whitespacesAndNewlines)
                if TelegramWeb.isUsernameLabel(value) { label = frame }
                else if value.hasPrefix("@"), let name = TelegramName.parse(value), !name.isEmpty { names.append((name, frame)) }
            }
            if let label, let hit = names.first(where: { TelegramWeb.sameProfileRow(label: label, name: $0.frame) }) { return hit.name }
            if depth < 40 { queue += ChatIdentityReader.array(node, kAXChildrenAttribute).map { ($0, depth + 1) } }
        }
        return nil
    }

    private static func text(_ node: AXUIElement, _ key: String) -> String { ChatIdentityReader.string(node, key) ?? "" }
}
