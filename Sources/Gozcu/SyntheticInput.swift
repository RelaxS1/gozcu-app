import AppKit
import Carbon.HIToolbox

/// Gözcü'nün ürettiği tuş olayları ve pano yardımcıları (Hazır Yanıtlar ve ⌃V cümle düzeltme ortak kullanır).
///
/// Üretilen her olay `marker` taşır; ortak olay musluğu bu olayları kullanıcı girişi saymaz
/// (OtoTıklayıcı da aynı değeri tanır).
enum SyntheticInput {
    static let marker: Int64 = 0x534E4950
    /// OtoTıklayıcı'nın kendi ürettiği olaylar.
    static let repeaterMarker: Int64 = 0x4F544F54

    static func isSynthetic(_ event: CGEvent) -> Bool {
        let value = event.getIntegerValueField(.eventSourceUserData)
        return value == marker || value == repeaterMarker
    }

    private static let source = CGEventSource(stateID: .hidSystemState)

    static func post(key: CGKeyCode, down: Bool, flags: CGEventFlags = []) {
        guard let event = CGEvent(keyboardEventSource: source, virtualKey: key, keyDown: down) else { return }
        event.flags = flags
        send(event)
    }

    static func tap(key: CGKeyCode, flags: CGEventFlags = [], times: Int = 1) {
        for _ in 0..<max(0, times) {
            post(key: key, down: true, flags: flags)
            post(key: key, down: false, flags: flags)
        }
    }

    /// Gerçek bir basış gibi: ⌘ aşağı, tuş aşağı/yukarı, ⌘ yukarı. Bazı uygulamalar (Catalyst) yalnız
    /// bayrak taşıyan tuş olayını kısayol saymaz.
    static func command(_ key: CGKeyCode) {
        let commandKey = CGKeyCode(kVK_Command)
        // Olaylar arasındaki kısa ara, ⌃V düzeltmesinde WhatsApp/Safari'de doğrulanmış düzendir.
        post(key: commandKey, down: true, flags: .maskCommand); usleep(8_000)
        post(key: key, down: true, flags: .maskCommand); usleep(8_000)
        post(key: key, down: false, flags: .maskCommand); usleep(8_000)
        post(key: commandKey, down: false)
    }

    /// Metni klavye olayı olarak yazar (pano kullanmaz). Satır sonu içermeyen metin içindir:
    /// sohbet uygulamalarında yazılan satır sonu mesajı gönderebilir.
    static func type(_ text: String) {
        let units = Array(text.utf16)
        var index = 0
        while index < units.count {
            var end = min(index + 20, units.count)
            // Vekil çiftini (emoji vb.) ortadan bölme.
            if end < units.count, UTF16.isLeadSurrogate(units[end - 1]) { end -= 1 }
            let chunk = Array(units[index..<end])
            for down in [true, false] {
                guard let event = CGEvent(keyboardEventSource: source, virtualKey: 0, keyDown: down) else { continue }
                event.flags = []
                chunk.withUnsafeBufferPointer { buffer in
                    event.keyboardSetUnicodeString(stringLength: buffer.count, unicodeString: buffer.baseAddress)
                }
                send(event)
            }
            index = end
        }
    }

    private static func send(_ event: CGEvent) {
        event.setIntegerValueField(.eventSourceUserData, value: marker)
        event.post(tap: .cghidEventTap)
    }

    /// Kullanıcı ⌘/⌥/⌃ (isteğe bağlı ⇧) tuşlarını bırakana kadar en çok `timeout` bekler.
    @discardableResult
    static func waitForModifierRelease(includingShift: Bool = true, timeout: TimeInterval = 1.5) -> Bool {
        var held: CGEventFlags = [.maskAlternate, .maskCommand, .maskControl]
        if includingShift { held.insert(.maskShift) }
        let deadline = Date().addingTimeInterval(timeout)
        while !CGEventSource.flagsState(.hidSystemState).intersection(held).isEmpty, Date() < deadline {
            RunLoop.current.run(until: Date().addingTimeInterval(0.02))
        }
        return CGEventSource.flagsState(.hidSystemState).intersection(held).isEmpty
    }

    // MARK: - Pano

    /// Panodaki her öğenin her türü, sırasıyla (yapıştıran uygulama ilk uygun türü seçer).
    typealias PasteboardSnapshot = [[(NSPasteboard.PasteboardType, Data)]]

    static func snapshot(_ pasteboard: NSPasteboard = .general) -> PasteboardSnapshot {
        (pasteboard.pasteboardItems ?? []).map { item in
            item.types.compactMap { type in item.data(forType: type).map { (type, $0) } }
        }
    }

    static func restore(_ saved: PasteboardSnapshot, to pasteboard: NSPasteboard = .general) {
        pasteboard.clearContents()
        guard !saved.isEmpty else { return }
        pasteboard.writeObjects(saved.map { entry in
            let item = NSPasteboardItem()
            for (type, data) in entry { item.setData(data, forType: type) }
            return item
        })
    }
}
