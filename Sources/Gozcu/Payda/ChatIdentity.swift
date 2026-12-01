import AppKit
import ApplicationServices
import GozcuCore

/// Öndeki sohbet: uygulama, pencere başlığı ve (okunabildiyse) karşı tarafın numarası.
struct ChatIdentity: Equatable {
    let bundleID: String
    let appName: String
    let windowTitle: String
    let phone: String?
    /// Başlıktaki kişi adı (rehberde kayıtlı kişide WhatsApp numara yerine adı gösterir).
    let chatName: String?

    /// Kayıtlı kişi için hatırlanan numaranın anahtarı.
    var nameKey: String? { chatName.map { "\(bundleID)|\($0)" } }

    /// Sohbet ipuçlarının bağlandığı anahtar: numara, yoksa kişi adı, yoksa pencere.
    var conversationKey: String { phone ?? nameKey ?? "\(bundleID)|\(windowTitle)" }

    /// Hesap eşlemesi için pencereyi ayırt eden metin. Ferdium başlığı "Ferdium - <servis> - …" olduğundan
    /// servis adı (açık WhatsApp hesabı) alınır; diğer uygulamalarda boş (uygulamanın tümü).
    var accountKey: String {
        let parts = windowTitle.components(separatedBy: " - ").map { $0.trimmingCharacters(in: .whitespaces) }
        if bundleID == "org.ferdium.ferdium-app", parts.count >= 2, parts[0] == "Ferdium" { return parts[1] }
        return ""
    }

    func with(phone: String) -> ChatIdentity {
        ChatIdentity(bundleID: bundleID, appName: appName, windowTitle: windowTitle, phone: phone, chatName: chatName)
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

    static func read(_ app: NSRunningApplication) -> ChatIdentity? {
        guard let bundleID = app.bundleIdentifier else { return nil }
        let root = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(root, 0.3)
        // Electron (Ferdium, Çoklu WhatsApp) web içeriğini ancak bu bayrakla erişilebilirliğe açar.
        electronLock.lock()
        let needsEnable = electronEnabled.insert(app.processIdentifier).inserted
        electronLock.unlock()
        if needsEnable { AXUIElementSetAttributeValue(root, "AXManualAccessibility" as CFString, kCFBooleanTrue) }
        guard let window = element(root, kAXFocusedWindowAttribute) ?? (array(root, kAXWindowsAttribute).first) else { return nil }
        let title = string(window, kAXTitleAttribute) ?? ""
        let header = self.frame(window).map { self.header(in: window, root: root, windowFrame: $0) }
        return ChatIdentity(bundleID: bundleID, appName: app.localizedName ?? bundleID, windowTitle: title,
                            phone: header?.phone, chatName: header?.phone == nil ? header?.name : nil)
    }

    /// Ferdium gibi çok hesaplı Electron uygulamalarında GİZLİ hesapların sohbet görünümleri de aynı konumda,
    /// erişilebilirlik ağacında durur (ölçüldü: başlık noktasında 3-4 numara üst üste). Açık hesap, klavye
    /// odağının (sohbet yazı kutusu) bulunduğu büyük web görünümüdür; arama yalnız onun içinde yapılır.
    static func activeWebArea(_ root: AXUIElement, windowFrame: CGRect) -> AXUIElement? {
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
        if let focused = element(root, kAXFocusedUIElementAttribute), let web = bigWebArea(from: focused) { return web }
        // 2) Odak başka yerdeyse: sohbet bölmesinde EKRANDA GÖRÜNEN öğeyi sor (isabet testi gizli görünümlere değmez).
        for (fx, fy) in [(0.66, 0.5), (0.66, 0.3), (0.5, 0.75)] {
            var hit: AXUIElement?
            let point = CGPoint(x: windowFrame.minX + windowFrame.width * fx, y: windowFrame.minY + windowFrame.height * fy)
            if AXUIElementCopyElementAtPosition(root, Float(point.x), Float(point.y), &hit) == .success, let hit,
               let web = bigWebArea(from: hit) { return web }
        }
        return nil
    }

    /// Sağ bölmenin üst şeridi (pencerenin sol %32'si sohbet listesi sayılır, üstten 150 pt).
    /// Numara bulunursa numara; bulunamazsa "Ad, durum" biçimli başlık düğmesinden kişi adı.
    /// Etkin web görünümü bulunamazsa ve şeritte birden çok FARKLI numara varsa hiçbirini almaz (yanlış kişi yerine boş).
    private static func header(in window: AXUIElement, root: AXUIElement, windowFrame: CGRect) -> (phone: String?, name: String?) {
        let band = CGRect(x: windowFrame.minX + windowFrame.width * 0.32, y: windowFrame.minY,
                          width: windowFrame.width * 0.68, height: 150)
        let active = activeWebArea(root, windowFrame: windowFrame)
        var queue: [(AXUIElement, Int)] = [(active ?? window, 0)]
        var name: String?
        var phones: [String] = []
        var visited = 0
        let deadline = Date().addingTimeInterval(0.15)
        while !queue.isEmpty, visited < 4_000, Date() < deadline {
            let (node, depth) = queue.removeFirst()
            visited += 1
            if let nodeFrame = frame(node), nodeFrame.height > 0, !nodeFrame.intersects(band) { continue }
            for key in [kAXValueAttribute, kAXTitleAttribute, kAXDescriptionAttribute] {
                guard let text = string(node, key), let nodeFrame = frame(node),
                      band.contains(CGPoint(x: nodeFrame.midX, y: nodeFrame.midY)) else { continue }
                let subject = ChatHeader.subject(text)
                if let phone = PaydaPhone.detect(in: subject) {
                    if active != nil { return (phone, nil) }
                    if !phones.contains(phone) { phones.append(phone) }
                }
                if name == nil, string(node, kAXRoleAttribute) == kAXButtonRole, text.contains(","),
                   !subject.isEmpty, subject.count <= 60, PaydaPhone.detect(in: subject) == nil {
                    name = subject
                }
            }
            if depth < 45 { queue.append(contentsOf: array(node, kAXChildrenAttribute).map { ($0, depth + 1) }) }
        }
        return phones.count == 1 ? (phones[0], nil) : (nil, phones.isEmpty ? name : nil)
    }

    /// Sohbet listesinin ekranda görünen satırları (yalnız açık hesabın listesi): numara, satır çerçevesi
    /// (erişilebilirlik koordinatı, sol üst köken) ve son mesaj saati. Mesaj önizlemesi okunmaz.
    static func listRows(_ app: NSRunningApplication) -> (window: CGRect, rows: [ChatListRow])? {
        let root = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(root, 0.3)
        guard let window = element(root, kAXFocusedWindowAttribute) ?? array(root, kAXWindowsAttribute).first,
              let windowFrame = frame(window) else { return nil }
        let scope = activeWebArea(root, windowFrame: windowFrame) ?? window
        guard let scopeFrame = frame(scope) else { return nil }
        // Liste: kapsamın sol %45'inde, en uzun tablo.
        var table: (AXUIElement, CGFloat)?
        var queue: [(AXUIElement, Int)] = [(scope, 0)]
        var visited = 0
        let deadline = Date().addingTimeInterval(0.25)
        while !queue.isEmpty, visited < 12_000, Date() < deadline {
            let (node, depth) = queue.removeFirst()
            visited += 1
            // Sohbet bölmesi (sağ) taranmaz: liste solda.
            if let nodeFrame = frame(node), nodeFrame.width > 0, nodeFrame.minX > scopeFrame.minX + scopeFrame.width * 0.45 { continue }
            if string(node, kAXRoleAttribute) == kAXTableRole, let tableFrame = frame(node),
               tableFrame.midX < scopeFrame.minX + scopeFrame.width * 0.45, tableFrame.height > (table?.1 ?? 200) {
                table = (node, tableFrame.height)
                continue
            }
            if depth < 45 { queue.append(contentsOf: array(node, kAXChildrenAttribute).map { ($0, depth + 1) }) }
        }
        if ProcessInfo.processInfo.environment["GOZCU_LISTE_TANI"] != nil {
            print("tanı: kapsam=\(string(scope, kAXRoleAttribute) ?? "?") gezilen=\(visited) tablo=\(table != nil) kuyruk=\(queue.count)")
        }
        guard let table = table?.0 else { return (windowFrame, []) }
        var rows: [ChatListRow] = []
        let candidates = array(table, kAXVisibleRowsAttribute).isEmpty ? array(table, kAXRowsAttribute) + array(table, kAXChildrenAttribute)
                                                                         : array(table, kAXVisibleRowsAttribute)
        var seenRows = Set<String>()
        for row in candidates {
            guard string(row, kAXRoleAttribute) == kAXRowRole, let rowFrame = frame(row),
                  rowFrame.maxY > windowFrame.minY + 90, rowFrame.minY < windowFrame.maxY - 10 else { continue }
            var phone: String?
            var time: String?
            var stack: [(AXUIElement, Int)] = [(row, 0)]
            while let (node, depth) = stack.popLast() {
                for key in [kAXValueAttribute, kAXTitleAttribute] {
                    guard let text = string(node, key) else { continue }
                    let subject = ChatHeader.subject(text)
                    if phone == nil, let found = PaydaPhone.detect(in: subject) { phone = found }
                    if time == nil, subject.range(of: #"^\d{1,2}[:.]\d{2}$"#, options: .regularExpression) != nil { time = subject }
                    else if time == nil, subject.count <= 12, subject.range(of: #"^(dün|Dün|gestern|Gestern|yesterday|Yesterday|\d{1,2}[./]\d{1,2}[./]\d{2,4}|[A-Za-zÇĞİÖŞÜçğıöşü]{2,11})$"#, options: .regularExpression) != nil,
                            let nodeFrame = frame(node), nodeFrame.minX > rowFrame.minX + rowFrame.width * 0.7 {
                        time = subject
                    }
                }
                if depth < 8 { stack.append(contentsOf: array(node, kAXChildrenAttribute).map { ($0, depth + 1) }) }
            }
            if let phone, seenRows.insert("\(phone)|\(Int(rowFrame.minY))").inserted {
                rows.append(ChatListRow(phone: phone, frame: rowFrame, time: time))
            }
        }
        return (windowFrame, rows)
    }

    private static func element(_ node: AXUIElement, _ key: String) -> AXUIElement? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, key as CFString, &value) == .success, let value,
              CFGetTypeID(value) == AXUIElementGetTypeID() else { return nil }
        return (value as! AXUIElement)
    }

    private static func array(_ node: AXUIElement, _ key: String) -> [AXUIElement] {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, key as CFString, &value) == .success else { return [] }
        return value as? [AXUIElement] ?? []
    }

    private static func string(_ node: AXUIElement, _ key: String) -> String? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, key as CFString, &value) == .success else { return nil }
        return value as? String
    }

    private static func frame(_ node: AXUIElement) -> CGRect? {
        var positionRef: CFTypeRef?, sizeRef: CFTypeRef?
        guard AXUIElementCopyAttributeValue(node, kAXPositionAttribute as CFString, &positionRef) == .success,
              AXUIElementCopyAttributeValue(node, kAXSizeAttribute as CFString, &sizeRef) == .success,
              let positionRef, let sizeRef else { return nil }
        var point = CGPoint.zero, size = CGSize.zero
        AXValueGetValue(positionRef as! AXValue, .cgPoint, &point)
        AXValueGetValue(sizeRef as! AXValue, .cgSize, &size)
        return CGRect(origin: point, size: size)
    }
}
