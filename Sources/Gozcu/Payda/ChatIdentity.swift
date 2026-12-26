import AppKit
import ApplicationServices
import GozcuCore

/// Öndeki sohbet: uygulama, pencere başlığı ve (okunabildiyse) karşı tarafın numarası.
struct ChatIdentity: Equatable, Sendable {
    let bundleID: String
    let appName: String
    let windowTitle: String
    let phone: String?
    /// Başlıktaki kişi adı (rehberde kayıtlı kişide WhatsApp numara yerine adı gösterir).
    let chatName: String?
    /// Telegram Web'in kişi kimliği (sayfa adresinden). Telegram'da görünen ad benzersiz değildir; varsa hafıza buna bağlanır.
    var peerID: String?
    /// Sohbet Telegram'da mı (Telegram uygulaması ya da Ferdium'da Telegram Web)?
    var isTelegram = false
    /// Numara/kullanıcı adı bu sohbetten okunmadı, daha önce yazılandan hatırlandı.
    var fromMemory = false

    /// Kayıtlı kişi için hatırlanan numaranın/kullanıcı adının anahtarı.
    var nameKey: String? {
        if let peerID { return "\(bundleID)|\(accountKey)|tg#\(peerID)" }
        return chatName.map { "\(bundleID)|\($0)" }
    }

    /// Kartta ve formda "okunamadı" yazısı.
    var unreadTitle: String { isTelegram ? "Kullanıcı adı okunamadı" : "Numara okunamadı" }

    /// Sohbet ipuçlarının bağlandığı anahtar: numara, yoksa kişi adı, yoksa pencere.
    var conversationKey: String { phone ?? nameKey ?? "\(bundleID)|\(windowTitle)" }

    /// Hesap eşlemesi için pencereyi ayırt eden metin. Ferdium başlığı "Ferdium - <servis> - …" olduğundan
    /// servis adı (açık WhatsApp hesabı) alınır; diğer uygulamalarda boş (uygulamanın tümü).
    var accountKey: String {
        guard bundleID == "org.ferdium.ferdium-app" else { return "" }
        let parts = windowTitle.components(separatedBy: " - ")
        if parts.count >= 2, parts[0].trimmingCharacters(in: .whitespaces) == "Ferdium" {
            return parts[1].trimmingCharacters(in: .whitespaces)
        }
        return ""
    }

    func with(phone: String, fromMemory: Bool = false) -> ChatIdentity {
        ChatIdentity(bundleID: bundleID, appName: appName, windowTitle: windowTitle, phone: phone, chatName: chatName,
                     peerID: peerID, isTelegram: isTelegram, fromMemory: fromMemory)
    }
}

/// Sohbet uygulamasının erişilebilirlik ağacından YALNIZ başlık şeridindeki numarayı okur.
/// Mesaj içeriği okunmaz; soldaki sohbet listesi (başka kişilerin numaraları) bilerek dışarıda bırakılır.
/// Erişilebilirlik çağrıları iş parçacığı güvenlidir; liste okuması arka plan kuyruğunda yapılır.
enum ChatIdentityReader {
    static let defaultChatApps: [String: String] = [
        "net.whatsapp.WhatsApp": "WhatsApp",
        "org.ferdium.ferdium-app": "Ferdium",
        "com.samiaktas.cokluwhatsapp": "Çoklu WhatsApp",
        "ru.keepcoder.Telegram": "Telegram",
    ]

    nonisolated(unsafe) private static var electronEnabled = Set<pid_t>()
    private static let electronLock = NSLock()

    private static func focusedWindow(for app: NSRunningApplication) -> (root: AXUIElement, window: AXUIElement)? {
        let root = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(root, 0.3)
        // Electron (Ferdium, Çoklu WhatsApp) web içeriğini ancak bu bayrakla erişilebilirliğe açar.
        electronLock.lock()
        if electronEnabled.count >= 64, !electronEnabled.contains(app.processIdentifier) { electronEnabled.removeAll() }
        let needsEnable = electronEnabled.insert(app.processIdentifier).inserted
        electronLock.unlock()
        if needsEnable { AXUIElementSetAttributeValue(root, "AXManualAccessibility" as CFString, kCFBooleanTrue) }
        guard let window = element(root, kAXFocusedWindowAttribute) ?? array(root, kAXWindowsAttribute).first else { return nil }
        return (root, window)
    }

    static func read(_ app: NSRunningApplication) -> ChatIdentity? { readWithNote(app).identity }

    /// Okumanın tanı notu (rapor için; kişisel veri yok): sohbet açık mı, açık hesap belirsiz mi, nasıl bulundu.
    struct ReadNote: Sendable {
        var chatOpen = false
        var ambiguous = false
        var trace = ""
        var milliseconds = 0
        /// Yalnız bellekte: Telegram profilinde görünen kısa metinler (profilin hangi sohbete ait olduğunu anlamak için). Rapora yazılmaz.
        var names: Set<String> = []
    }

    static func readWithNote(_ app: NSRunningApplication) -> (identity: ChatIdentity?, note: ReadNote) {
        let start = ContinuousClock.now
        var note = ReadNote()
        guard let bundleID = app.bundleIdentifier, let (root, window) = focusedWindow(for: app) else {
            note.trace = "pencere yok"
            return (nil, note)
        }
        let title = string(window, kAXTitleAttribute) ?? ""
        if bundleID == TelegramReader.bundleID {
            let start = ContinuousClock.now
            let read = TelegramReader.readNative(window)
            note.chatOpen = read.chatOpen
            note.names = read.names
            note.milliseconds = Int((ContinuousClock.now - start) / .milliseconds(1))
            note.trace = "Telegram uygulaması · \(read.trace) · \(note.milliseconds) ms"
            return (ChatIdentity(bundleID: bundleID, appName: app.localizedName ?? bundleID, windowTitle: title,
                                 phone: read.phone, chatName: read.phone == nil || PaydaPhone.isUsername(read.phone) ? read.name : nil,
                                 isTelegram: true), note)
        }
        if let windowFrame = self.frame(window), let web = activeWebArea(root, windowFrame: windowFrame),
           let telegram = TelegramReader.readWeb(web) {
            note.chatOpen = telegram.username != nil || telegram.peerID != nil
            note.trace = "Telegram Web · kullanıcı adı \(telegram.username == nil ? "yok" : "var") · kimlik \(telegram.peerID == nil ? "yok" : "var")"
            return (ChatIdentity(bundleID: bundleID, appName: app.localizedName ?? bundleID, windowTitle: title,
                                 phone: telegram.username, chatName: nil, peerID: telegram.peerID, isTelegram: true), note)
        }
        var header: HeaderRead?
        if let windowFrame = self.frame(window) {
            let read = self.header(in: window, root: root, windowFrame: windowFrame)
            header = read
            // Sohbet açık: odak sağ bölmenin alt yarısındaki yazı kutusunda (WhatsApp'ta mesaj kutusu).
            var focusPart = "odak yok"
            if let focused = element(root, kAXFocusedUIElementAttribute) {
                let role = string(focused, kAXRoleAttribute) ?? "?"
                focusPart = "odak \(role)"
                if role == "AXTextArea", let f = frame(focused),
                   f.midX > windowFrame.minX + windowFrame.width * 0.32, f.midY > windowFrame.midY {
                    note.chatOpen = true
                    focusPart += " (yazı kutusu)"
                }
            }
            note.ambiguous = bundleID == "org.ferdium.ferdium-app" && read.how == "yok" && read.phoneCount > 1
            note.trace = "görünüm \(read.how) · şeritte \(read.phoneCount) numara · ad \(read.name == nil ? "yok" : "var") · "
                + "\(read.visited) öğe · \(focusPart)"
        } else {
            note.trace = "pencere çerçevesi yok"
        }
        let elapsed = ContinuousClock.now - start
        note.milliseconds = Int(elapsed.components.seconds * 1000 + elapsed.components.attoseconds / 1_000_000_000_000_000)
        note.trace += " · \(note.milliseconds) ms"
        return (ChatIdentity(bundleID: bundleID, appName: app.localizedName ?? bundleID, windowTitle: title,
                             phone: header?.phone, chatName: header?.phone == nil ? header?.name : nil), note)
    }

    /// Ferdium gibi çok hesaplı Electron uygulamalarında GİZLİ hesapların sohbet görünümleri de aynı konumda,
    /// erişilebilirlik ağacında durur (ölçüldü: başlık noktasında 3-4 numara üst üste). Açık hesap, klavye
    /// odağının (sohbet yazı kutusu) bulunduğu büyük web görünümüdür; arama yalnız onun içinde yapılır.
    static func activeWebArea(_ root: AXUIElement, windowFrame: CGRect) -> AXUIElement? {
        activeWebAreaWithSource(root, windowFrame: windowFrame)?.area
    }

    static func activeWebAreaWithSource(_ root: AXUIElement, windowFrame: CGRect) -> (area: AXUIElement, how: String)? {
        func bigWebArea(from start: AXUIElement) -> AXUIElement? {
            var node = start
            for _ in 0..<80 {
                if string(node, kAXRoleAttribute) == "AXWebArea", let nodeFrame = frame(node), nodeFrame.width > windowFrame.width * 0.5 {
                    return node
                }
                guard let parent = element(node, kAXParentAttribute) else { return nil }
                node = parent
            }
            return nil
        }
        // 1) Klavye odağı (sohbet yazı kutusu) açık hesabın görünümündedir.
        if let focused = element(root, kAXFocusedUIElementAttribute), let web = bigWebArea(from: focused) { return (web, "odak") }
        // 2) Odak başka yerdeyse: sohbet bölmesinde EKRANDA GÖRÜNEN öğeyi sor (isabet testi gizli görünümlere değmez).
        for (fx, fy) in [(0.66, 0.5), (0.66, 0.3), (0.5, 0.75)] {
            var hit: AXUIElement?
            let point = CGPoint(x: windowFrame.minX + windowFrame.width * fx, y: windowFrame.minY + windowFrame.height * fy)
            if AXUIElementCopyElementAtPosition(root, Float(point.x), Float(point.y), &hit) == .success, let hit,
               let web = bigWebArea(from: hit) { return (web, "isabet") }
        }
        return nil
    }

    /// Sağ bölmenin üst şeridi (pencerenin sol %32'si sohbet listesi sayılır, üstten 150 pt).
    /// Numara bulunursa numara; bulunamazsa "Ad, durum" biçimli başlık düğmesinden kişi adı.
    /// Etkin web görünümü bulunamazsa ve şeritte birden çok FARKLI numara varsa hiçbirini almaz (yanlış kişi yerine boş).
    struct HeaderRead {
        var phone: String?
        var name: String?
        var how: String
        var phoneCount: Int
        var visited: Int
    }

    private static func header(in window: AXUIElement, root: AXUIElement, windowFrame: CGRect) -> HeaderRead {
        let band = CGRect(x: windowFrame.minX + windowFrame.width * 0.32, y: windowFrame.minY,
                          width: windowFrame.width * 0.68, height: 150)
        let found = activeWebAreaWithSource(root, windowFrame: windowFrame)
        let active = found?.area
        let how = found?.how ?? "yok"
        var queue: [(AXUIElement, Int)] = [(active ?? window, 0)]
        var name: String?
        var phones: [String] = []
        var visited = 0
        let deadline = ContinuousClock.now.advanced(by: .milliseconds(150))
        while visited < queue.count, visited < 4_000, ContinuousClock.now < deadline {
            let (node, depth) = queue[visited]
            visited += 1
            if let nodeFrame = frame(node) {
                if nodeFrame.height > 0, !nodeFrame.intersects(band) { continue }
                if band.contains(CGPoint(x: nodeFrame.midX, y: nodeFrame.midY)) {
                    for text in strings(node, keys: [kAXValueAttribute, kAXTitleAttribute, kAXDescriptionAttribute]) {
                        let subject = ChatHeader.subject(text)
                        if let phone = PaydaPhone.detect(in: subject) {
                            if active != nil { return HeaderRead(phone: phone, name: nil, how: how, phoneCount: 1, visited: visited) }
                            if !phones.contains(phone) { phones.append(phone) }
                        } else if name == nil, text.contains(","), !subject.isEmpty, subject.count <= 60,
                                  string(node, kAXRoleAttribute) == kAXButtonRole {
                            name = subject
                        }
                    }
                }
            }
            if depth < 45 { queue.append(contentsOf: array(node, kAXChildrenAttribute).map { ($0, depth + 1) }) }
        }
        return phones.count == 1
            ? HeaderRead(phone: phones[0], name: nil, how: how, phoneCount: 1, visited: visited)
            : HeaderRead(phone: nil, name: phones.isEmpty ? name : nil, how: how, phoneCount: phones.count, visited: visited)
    }

    /// Sohbet listesinin ekranda görünen satırları (yalnız açık hesabın listesi): numara, satır çerçevesi
    /// (erişilebilirlik koordinatı, sol üst köken) ve son mesaj saati. Mesaj önizlemesi okunmaz.
    static func listRows(_ app: NSRunningApplication) -> (window: CGRect, rows: [ChatListRow])? {
        guard let (root, window) = focusedWindow(for: app), let windowFrame = frame(window) else { return nil }
        if app.bundleIdentifier == TelegramReader.bundleID { return (windowFrame, TelegramReader.nativeRows(window, windowFrame: windowFrame)) }
        let web = activeWebArea(root, windowFrame: windowFrame)
        if let web, let bundleID = app.bundleIdentifier,
           let rows = TelegramReader.webRows(web, bundleID: bundleID, windowTitle: string(window, kAXTitleAttribute) ?? "") {
            return (windowFrame, rows)
        }
        let scope = web ?? window
        guard let scopeFrame = frame(scope) else { return nil }
        // Liste: kapsamın sol %45'inde, en uzun tablo.
        var table: (AXUIElement, CGFloat)?
        var queue: [(AXUIElement, Int)] = [(scope, 0)]
        var visited = 0
        let deadline = ContinuousClock.now.advanced(by: .milliseconds(250))
        while visited < queue.count, visited < 12_000, ContinuousClock.now < deadline {
            let (node, depth) = queue[visited]
            visited += 1
            // Sohbet bölmesi (sağ) taranmaz: liste solda.
            if let nodeFrame = frame(node) {
                if nodeFrame.width > 0, nodeFrame.minX > scopeFrame.minX + scopeFrame.width * 0.45 { continue }
                if nodeFrame.midX < scopeFrame.minX + scopeFrame.width * 0.45, nodeFrame.height > (table?.1 ?? 200),
                   string(node, kAXRoleAttribute) == kAXTableRole {
                    table = (node, nodeFrame.height)
                    continue
                }
            }
            if depth < 45 { queue.append(contentsOf: array(node, kAXChildrenAttribute).map { ($0, depth + 1) }) }
        }
        if ProcessInfo.processInfo.environment["GOZCU_LISTE_TANI"] != nil {
            print("tanı: kapsam=\(string(scope, kAXRoleAttribute) ?? "?") gezilen=\(visited) tablo=\(table != nil) kuyruk=\(queue.count - visited)")
        }
        guard let table = table?.0 else { return (windowFrame, []) }
        var rows: [ChatListRow] = []
        let visibleRows = array(table, kAXVisibleRowsAttribute)
        let candidates = visibleRows.isEmpty ? array(table, kAXRowsAttribute) + array(table, kAXChildrenAttribute) : visibleRows
        var seenRows = Set<String>()
        for row in candidates {
            guard string(row, kAXRoleAttribute) == kAXRowRole, let rowFrame = frame(row),
                  rowFrame.maxY > windowFrame.minY + 90, rowFrame.minY < windowFrame.maxY - 10 else { continue }
            var phone: String?
            var time: String?
            var stack: [(AXUIElement, Int)] = [(row, 0)]
            while let (node, depth) = stack.popLast() {
                for text in strings(node, keys: [kAXValueAttribute, kAXTitleAttribute]) {
                    let subject = ChatHeader.subject(text)
                    if phone == nil, let found = PaydaPhone.detect(in: subject) { phone = found }
                    if time == nil, matches(subject, clockPattern) { time = subject }
                    else if time == nil, subject.count <= 12, matches(subject, dayPattern),
                            let nodeFrame = frame(node), nodeFrame.minX > rowFrame.minX + rowFrame.width * 0.7 {
                        time = subject
                    }
                }
                if phone != nil, time != nil { break }
                if depth < 8 { stack.append(contentsOf: array(node, kAXChildrenAttribute).map { ($0, depth + 1) }) }
            }
            if let phone, seenRows.insert("\(phone)|\(Int(rowFrame.minY))").inserted {
                rows.append(ChatListRow(phone: phone, frame: rowFrame, time: time))
            }
        }
        return (windowFrame, rows)
    }

    static func element(_ node: AXUIElement, _ key: String) -> AXUIElement? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, key as CFString, &value) == .success, let value,
              CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
        return (value as! AXUIElement)
    }

    static func array(_ node: AXUIElement, _ key: String) -> [AXUIElement] {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, key as CFString, &value) == .success else { return [] }
        return value as? [AXUIElement] ?? []
    }

    static func string(_ node: AXUIElement, _ key: String) -> String? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, key as CFString, &value) == .success else { return nil }
        return value as? String
    }

    private static let clockPattern = try! NSRegularExpression(pattern: #"^\d{1,2}[:.]\d{2}$"#)
    private static let dayPattern = try! NSRegularExpression(pattern: #"^(dün|Dün|gestern|Gestern|yesterday|Yesterday|\d{1,2}[./]\d{1,2}[./]\d{2,4}|[A-Za-zÇĞİÖŞÜçğıöşü]{2,11})$"#)

    private static func matches(_ text: String, _ pattern: NSRegularExpression) -> Bool {
        pattern.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) != nil
    }

    private static func attributes(_ node: AXUIElement, _ keys: [String]) -> [Any]? {
        var values: CFArray?
        guard AXUIElementCopyMultipleAttributeValues(node, keys as CFArray, [], &values) == .success else { return nil }
        return values as? [Any]
    }

    private static func strings(_ node: AXUIElement, keys: [String]) -> [String] {
        if let values = attributes(node, keys) { return values.compactMap { $0 as? String } }
        return keys.compactMap { string(node, $0) }
    }

    static func frame(_ node: AXUIElement) -> CGRect? {
        if let values = attributes(node, [kAXPositionAttribute, kAXSizeAttribute]), values.count == 2 {
            return frame(position: values[0] as CFTypeRef, size: values[1] as CFTypeRef)
        }
        var positionRef: CFTypeRef?, sizeRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, kAXPositionAttribute as CFString, &positionRef) == .success,
              AXUIElementCopyAttributeValue(node, kAXSizeAttribute as CFString, &sizeRef) == .success,
              let positionRef, let sizeRef else { return nil }
        return frame(position: positionRef, size: sizeRef)
    }

    private static func frame(position: CFTypeRef, size sizeRef: CFTypeRef) -> CGRect? {
        guard CFGetTypeID(position) == AXValueGetTypeID(), CFGetTypeID(sizeRef) == AXValueGetTypeID() else { return nil }
        var point = CGPoint.zero, size = CGSize.zero
        guard AXValueGetValue(position as! AXValue, .cgPoint, &point),
              AXValueGetValue(sizeRef as! AXValue, .cgSize, &size) else { return nil }
        return CGRect(origin: point, size: size)
    }
}
