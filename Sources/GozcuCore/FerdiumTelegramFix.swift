import Foundation

/// Ferdium'da Telegram Web'in A sürümünden bildirim gelmiyor (ferdium-app#2521). Ferdium her servisin klasöründeki `user.js`
/// dosyasını sayfaya yükler; düzeltme oraya konur, Ferdium'un kendi dosyalarına dokunulmaz. Aynı dosya K sürümünde sohbet
/// listesindeki kişilerin kullanıcı adını satıra işaretler (`TelegramListMark`): liste etiketleri onunla çalışır.
/// (Windows: Gozcu.Core/FerdiumTelegramFix.cs ile aynı kurallar.)
public enum FerdiumTelegramFix {
    public enum Status: Equatable, Sendable {
        /// Ferdium'da Telegram servisi yok.
        case noTelegram
        /// Düzeltme yerinde.
        case installed
        /// Şimdi yazıldı; Ferdium'daki Telegram yeniden yüklenince çalışır.
        case written
        /// Klasörde kullanıcının kendi `user.js` dosyası var: dokunulmaz.
        case ownScript
        case removed
        case failed(String)
    }

    static let mark = "// Gozcu: Ferdium Telegram bildirimi"

    /// - Parameter recipe: Ferdium veri klasöründeki `recipes/telegram`.
    public static func apply(to recipe: URL, enabled: Bool, script: String = FerdiumTelegramScript.text) -> Status {
        let file = recipe.appendingPathComponent("user.js")
        guard let package = try? Data(contentsOf: recipe.appendingPathComponent("package.json")),
              let json = try? JSONSerialization.jsonObject(with: package) as? [String: Any],
              json["id"] as? String == "telegram" else { return .noTelegram }
        let exists = FileManager.default.fileExists(atPath: file.path)
        let current = try? String(contentsOf: file, encoding: .utf8)
        let ours = current?.hasPrefix(mark) ?? false
        let builtIn = ["index.js", "webview.js"].contains {
            (try? String(contentsOf: recipe.appendingPathComponent($0), encoding: .utf8))?.contains("showMessageNotification") ?? false
        }
        // Ferdium'un tarifi bildirimi kendisi düzelttiyse yalnız liste işareti kalır (çift bildirim olmasın).
        let script = builtIn ? script.replacingOccurrences(of: "fixNotifications = true", with: "fixNotifications = false") : script
        do {
            guard enabled else {
                if ours { try FileManager.default.removeItem(at: file) }
                return .removed
            }
            if current == script { return .installed }
            guard !exists || ours || isTemplate(current) else { return .ownScript }
            try script.write(to: file, atomically: true, encoding: .utf8)
            return .written
        } catch { return .failed(error.localizedDescription) }
    }

    /// Ferdium'un "Open user.js" düğmesiyle oluşturduğu boş örnek.
    static func isTemplate(_ text: String?) -> Bool {
        guard let text else { return false }
        let compact = text.filter { !$0.isWhitespace }
        return compact == #"module.exports=(config,Ferdium)=>{//Writeyourscriptshereconsole.log("Hello,World!",config);};"#
    }
}
