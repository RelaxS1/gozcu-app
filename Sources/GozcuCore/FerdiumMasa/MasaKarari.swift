/// Masanın ne zaman açılıp ne zaman şeride ineceğine karar verir (saf mantık; pencereye dokunmaz).
///
/// - Bir hesabın okunmamış sayısı ARTINCA (yeni ileti) masa öne gelir; klavye olduğu yerde kalır.
/// - Ferdium'a tıklanınca ya da şeride basılınca masa açılır (şeritte Ferdium da öne alınır).
/// - Masa açıkken yan ekranda BAŞKA bir pencere öne gelince masa şeride iner. Ferdium'a bakıldıysa (ya da okunmamış
///   kalmadıysa) başka herhangi bir uygulamaya geçmek de yeter; bildirimle açılıp hiç bakılmadıysa masa hatırlatıcı
///   olarak açık kalır. Sabitlenmişse yalnız "Küçült" kapatır.
/// Sayılar "seviye"dir (bkz. `FerdiumHesap.seviye`): nokta rozeti de yeni ileti sayılır.
public struct MasaKarari: Sendable {
    public enum Olay: Equatable, Sendable {
        /// Kenar çubuğundan hesap → seviye (okunamadıysa nil) ve Dock rozetinin seviyesi (okunamadıysa nil).
        case okunmamis([String: Int]?, toplam: Int?)
        case ferdiumOnde
        case seritTiklandi
        case baskaPencereOnde(yanEkranda: Bool)
        case kucult
        case ferdiumKapandi
    }

    public enum Eylem: Equatable, Sendable {
        case calismaAc(neden: String, etkinlestir: Bool)
        case sakineDon(neden: String)
    }

    public private(set) var hal: MasaHali = .sakin
    public var sabit = false
    public var bildirimdeAc: Bool
    /// En son yeni ileti gelen hesap (şeritte vurgulanır).
    public private(set) var sonBildirim: String?
    private var sayilar: [String: Int]?
    private var toplam: Int?
    /// Masa açıkken Ferdium'a bakıldı mı (öne alındı ya da kullanıcı açtı).
    private var goruldu = false

    public init(bildirimdeAc: Bool = true) {
        self.bildirimdeAc = bildirimdeAc
    }

    public var toplamOkunmamis: Int {
        if let sayilar { return sayilar.values.reduce(0, +) }
        return toplam ?? 0
    }

    public mutating func isle(_ olay: Olay) -> Eylem? {
        switch olay {
        case let .okunmamis(yeni, yeniToplam):
            let onceki = sayilar
            let oncekiToplam = toplam
            if let yeni { sayilar = yeni }
            if let yeniToplam { toplam = yeniToplam }
            var artan: [String] = []
            if let onceki, let yeni {
                artan = yeni.filter { $0.value > (onceki[$0.key] ?? 0) }.map(\.key).sorted()
            }
            // Kenar okunamazsa Dock toplamı yedek sinyaldir.
            let toplamArtti = yeni == nil && oncekiToplam != nil && (yeniToplam ?? 0) > (oncekiToplam ?? 0)
            guard !artan.isEmpty || toplamArtti else { return nil }
            sonBildirim = artan.first ?? sonBildirim
            guard bildirimdeAc, hal == .sakin else { return nil }
            hal = .calisma
            goruldu = false
            return .calismaAc(neden: artan.first.map { "yeni ileti: \($0)" } ?? "yeni ileti", etkinlestir: false)
        case .ferdiumOnde:
            goruldu = true
            guard hal == .sakin else { return nil }
            hal = .calisma
            return .calismaAc(neden: "Ferdium öne alındı", etkinlestir: false)
        case .seritTiklandi:
            guard hal == .sakin else { return nil }
            hal = .calisma
            goruldu = true
            return .calismaAc(neden: "şeride tıklandı", etkinlestir: true)
        case let .baskaPencereOnde(yanEkranda):
            guard hal == .calisma, !sabit, yanEkranda || goruldu || toplamOkunmamis == 0 else { return nil }
            hal = .sakin
            return .sakineDon(neden: yanEkranda ? "yan ekranda başka pencere" : "Ferdium'a bakıldı, başka işe geçildi")
        case .kucult:
            sabit = false
            guard hal == .calisma else { return nil }
            hal = .sakin
            return .sakineDon(neden: "küçült")
        case .ferdiumKapandi:
            sayilar = nil
            toplam = nil
            sabit = false
            let acikti = hal == .calisma
            hal = .sakin
            return acikti ? .sakineDon(neden: "Ferdium kapandı") : nil
        }
    }

    /// Masa elle (ayar sayfası "Şimdi göster") açıldı.
    public mutating func elleAc() -> Eylem? {
        guard hal == .sakin else { return nil }
        hal = .calisma
        goruldu = true
        return .calismaAc(neden: "elle", etkinlestir: true)
    }
}
