import Foundation
import GozcuCore

/// Sohbet uygulaması (ve isteğe bağlı pencere başlığı) → Payda hesabı eşlemesi.
struct PaydaAccountMapping: Codable, Equatable, Identifiable {
    var id = UUID()
    var bundleID: String
    var appName: String
    /// Boşsa uygulamanın tüm pencereleri; doluysa yalnız başlığında bu metin geçen pencere (ör. Ferdium servisi).
    var titleContains: String
    var account: String

    func matches(_ chat: ChatIdentity) -> Bool {
        guard chat.bundleID == bundleID else { return false }
        let needle = titleContains.trimmingCharacters(in: .whitespaces)
        return needle.isEmpty || chat.windowTitle.localizedCaseInsensitiveContains(needle)
    }
}

/// Gözcü'nün Payda ayarları (UserDefaults; şifre/belirteç burada değil, Anahtar Zinciri'nde).
struct PaydaSettings: Codable, Equatable {
    /// Varsayılan canlı; giriş yapılmadıkça hiçbir şey olmaz. Emülatör yalnız test için seçilir.
    var environment: PaydaEnvironment = .live
    var projectID: String?
    var projectName: String?
    var mappings: [PaydaAccountMapping] = []
    var showCustomerCard = true
    var collectHints = true
    var lastTone: [String: String] = [:]
    /// Rehberde kayıtlı kişiler: "uygulama|ad" → numara (formda bir kez yazılınca hatırlanır; yalnız bu Mac'te).
    var knownNumbers: [String: String] = [:]
    /// Satış formunda gösterilecek kategoriler (sırayla). İsteğe bağlı alan: eski kayıtlı ayarlar bozulmadan okunur.
    var saleCategoryOrder: [String]?

    var saleOrder: [String] { saleCategoryOrder ?? PaydaCategories.defaultSale }
    /// Görüşmedeki "Ne istiyor?" seçenekleri (sırayla). İsteğe bağlı alan.
    var touchCategoryOrder: [String]?
    /// Sohbet listesinde müşteri/boş yapıyor/yeni işaretleri (isteğe bağlı alan; varsayılan açık).
    var showListBadges: Bool?
    var listBadgesEnabled: Bool { showListBadges ?? true }
    var touchOrder: [String] {
        guard let order = touchCategoryOrder else { return PaydaCategories.defaultTouch }
        return order + PaydaCategories.requiredTouch.filter { label in
            !order.contains { $0.caseInsensitiveCompare(label) == .orderedSame }
        }
    }
    /// Gün sonu "doldurulmadı" bildirimi (yalnız bu Mac'e, kullanıcının kendisine). İsteğe bağlı alanlar.
    var endOfDayEnabled: Bool?
    /// Gece yarısından itibaren dakika (varsayılan 23:30).
    var endOfDayMinutes: Int?
    var endOfDayOn: Bool { endOfDayEnabled ?? true }
    var endOfDayTime: (hour: Int, minute: Int) {
        let value = min(max(endOfDayMinutes ?? (23 * 60 + 30), 0), 23 * 60 + 59)
        return (value / 60, value % 60)
    }
    /// Ekip kayıtlarında kartı/listeyi kendiliğinden tazele (varsayılan açık).
    var liveRefreshEnabled: Bool?
    var liveRefreshOn: Bool { liveRefreshEnabled ?? true }
    /// Seslendirme: Payda hesabı → Payda'daki ses takma adı (boşsa ad eşleşmesi / tek ses).
    var voiceOverrides: [String: String]?
    /// Müşteri kartının yeri (sürükleyip bırakınca kaydedilir; yoksa sağ üst köşe). İsteğe bağlı alan.
    var cardPlacement: CardPlacement?

    private static let key = "paydaAyarlari"

    static func load() -> PaydaSettings {
        guard let data = UserDefaults.standard.data(forKey: key),
              let value = try? JSONDecoder().decode(PaydaSettings.self, from: data) else { return PaydaSettings() }
        return value
    }

    func save() {
        if let data = try? JSONEncoder().encode(self) { UserDefaults.standard.set(data, forKey: Self.key) }
    }

    /// En özel eşleme kazanır (başlık koşulu olan, olmayana göre önce).
    func account(for chat: ChatIdentity) -> String? {
        mappings.filter { $0.matches(chat) }
            .sorted { !$0.titleContains.isEmpty && $1.titleContains.isEmpty }
            .first?.account
    }
}
