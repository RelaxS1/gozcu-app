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

    // MARK: - Telegram Web

    /// Aynı kişi için profil araması en çok 2 sn'de bir (tek okuma kuyruğundan çağrılır).
    nonisolated(unsafe) private static var scan: (peer: String, at: Date, username: String?) = ("", .distantPast, nil)
    private static let lock = NSLock()

    /// Sayfa Telegram Web değilse nil. Grup/kanalda ya da sohbet seçili değilken alanlar boştur.
    static func readWeb(_ area: AXUIElement) -> TelegramWeb? {
        guard var web = TelegramWeb(url: address(area)) else { return nil }
        if web.isGroup { return TelegramWeb(username: nil, peerID: nil) }
        guard let peer = web.peerID else { return web }
        lock.lock()
        let last = scan
        lock.unlock()
        if last.peer == peer, last.username != nil || Date().timeIntervalSince(last.at) < 2 {
            web.username = last.username
            return web
        }
        var username = profileUsername(area)
        if username != nil {
            // Sohbet değişirken önceki kişinin profili kısa süre ekranda kalır ama adres yenisidir: canlandırma bitince
            // ad hâlâ aynıysa ve adres değişmediyse bu kişinindir.
            Thread.sleep(forTimeInterval: 0.6)
            if profileUsername(area) != username || TelegramWeb(url: address(area))?.peerID != peer { username = nil }
        }
        lock.lock()
        scan = (peer, Date(), username)
        lock.unlock()
        web.username = username
        return web
    }

    private static func address(_ area: AXUIElement) -> String? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(area, kAXURLAttribute as CFString, &value) == .success else { return nil }
        return (value as? URL)?.absoluteString ?? value as? String
    }

    /// Profil sağ sütundadır: yalnız sayfanın sağ yarısındaki "Kullanıcı adı" etiketi ve en çok üç kat yukarısı.
    private static func profileUsername(_ area: AXUIElement) -> String? {
        guard let page = ChatIdentityReader.frame(area) else { return nil }
        var queue = [(area, 0)]
        var visited = 0
        let deadline = ContinuousClock.now.advanced(by: .milliseconds(200))
        while visited < queue.count, visited < 4_000, ContinuousClock.now < deadline {
            let (node, depth) = queue[visited]
            visited += 1
            if let frame = ChatIdentityReader.frame(node), frame.width > 0, frame.maxX < page.midX { continue }
            if text(node, kAXRoleAttribute) == kAXStaticTextRole, TelegramWeb.isUsernameLabel(text(node, kAXValueAttribute)) {
                return around(node)
            }
            if depth < 40 { queue += ChatIdentityReader.array(node, kAXChildrenAttribute).map { ($0, depth + 1) } }
        }
        return nil
    }

    private static func around(_ label: AXUIElement) -> String? {
        var node = label
        for _ in 0..<4 {
            guard let parent = ChatIdentityReader.element(node, kAXParentAttribute),
                  (ChatIdentityReader.frame(parent)?.height ?? 999) <= 160 else { return nil }
            node = parent
            var stack = [node]
            var seen = 0
            while let next = stack.popLast(), seen < 60 {
                seen += 1
                let value = text(next, kAXValueAttribute).trimmingCharacters(in: .whitespacesAndNewlines)
                if value.hasPrefix("@"), let name = TelegramName.parse(value), !name.isEmpty { return name }
                stack += ChatIdentityReader.array(next, kAXChildrenAttribute)
            }
        }
        return nil
    }

    private static func text(_ node: AXUIElement, _ key: String) -> String { ChatIdentityReader.string(node, key) ?? "" }
}
