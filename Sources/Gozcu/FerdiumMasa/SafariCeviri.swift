import AppKit
import ApplicationServices
import GozcuCore

/// Çeviri penceresi: Safari'de sekmelerinden biri Google Çeviri ya da Supertext olan pencere.
/// Yoksa (Ferdium açılınca) yeni bir Safari penceresinde sekme olarak açılır. Diğer Safari pencerelerine dokunulmaz.
enum SafariCeviri {
    static let kimlik = "com.apple.Safari"

    static var safari: NSRunningApplication? { NSRunningApplication.runningApplications(withBundleIdentifier: kimlik).first }

    /// Çeviri penceresi (küçültülmüş olabilir); yoksa nil.
    static func pencere() -> AXUIElement? {
        guard let safari else { return nil }
        let uygulama = MasaAX.uygulama(safari.processIdentifier)
        for pencere in MasaAX.pencereler(uygulama) {
            if CeviriSekmesi.ceviriMi(MasaAX.metin(pencere, kAXTitleAttribute) ?? "") { return pencere }
            if sekmeBasliklari(pencere).contains(where: CeviriSekmesi.ceviriMi) { return pencere }
        }
        return nil
    }

    /// Sekme çubuğundaki başlıklar (sayfa içeriğine inilmez).
    static func sekmeBasliklari(_ pencere: AXUIElement) -> [String] {
        var basliklar: [String] = []
        var gezilen = 0
        func gez(_ oge: AXUIElement, _ derinlik: Int) {
            guard derinlik < 6, gezilen < 300 else { return }
            for cocuk in MasaAX.cocuklar(oge) {
                gezilen += 1
                let rol = MasaAX.metin(cocuk, kAXRoleAttribute)
                if rol == "AXRadioButton" {
                    if let baslik = MasaAX.metin(cocuk, kAXTitleAttribute) { basliklar.append(baslik) }
                    continue
                }
                if rol == "AXTabGroup" || rol == "AXWebArea" || rol == "AXScrollArea" { continue }
                gez(cocuk, derinlik + 1)
            }
        }
        gez(pencere, 0)
        return basliklar
    }

    /// Çeviri sayfalarını YENİ bir Safari penceresinde sekme olarak açar. İlk seferde macOS "Gözcü, Safari'yi
    /// denetlemek istiyor" diye sorar; izin verilmezse sayfalar yine Safari'ye gönderilir (Safari'nin seçtiği pencerede).
    /// Bekler: arka plan kuyruğundan çağrılmalı.
    static func ac(_ adresler: [String]) -> String {
        let temiz = adresler.compactMap { URL(string: $0.trimmingCharacters(in: .whitespaces)) }
            .filter { $0.scheme == "https" || $0.scheme == "http" }
        guard let ilk = temiz.first else { return "Çeviri adresi yok." }
        func kacis(_ metin: String) -> String {
            metin.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"")
        }
        var betik = "tell application id \"\(kimlik)\"\n  make new document with properties {URL:\"\(kacis(ilk.absoluteString))\"}\n"
        if temiz.count > 1 {
            betik += "  tell front window\n"
            for adres in temiz.dropFirst() {
                betik += "    make new tab at end of tabs with properties {URL:\"\(kacis(adres.absoluteString))\"}\n"
            }
            betik += "    set current tab to tab 1\n  end tell\n"
        }
        betik += "end tell"
        let surec = Process()
        surec.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
        surec.arguments = ["-e", betik]
        let hata = Pipe()
        surec.standardError = hata
        surec.standardOutput = FileHandle.nullDevice
        do { try surec.run() } catch { return "Safari'ye ulaşılamadı." }
        surec.waitUntilExit()
        if surec.terminationStatus == 0 { return "Çeviri penceresi açıldı." }
        let mesaj = String(data: hata.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
        let ayar = NSWorkspace.OpenConfiguration()
        ayar.activates = false
        if let uygulama = NSWorkspace.shared.urlForApplication(withBundleIdentifier: kimlik) {
            NSWorkspace.shared.open(temiz, withApplicationAt: uygulama, configuration: ayar)
        }
        return mesaj.contains("-1743")
            ? "Safari izni yok: Sistem Ayarları › Gizlilik ve Güvenlik › Otomasyon › Gözcü › Safari'yi aç. Sayfalar Safari'nin seçtiği pencerede açıldı."
            : "Yeni Safari penceresi açılamadı; sayfalar Safari'nin seçtiği pencerede açıldı."
    }
}
