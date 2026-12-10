/// Masanın ne zaman açılıp ne zaman şeride ineceğine karar verir (saf mantık; pencereye dokunmaz).
///
/// - Bir hesabın okunmamış sayısı ARTINCA (yeni ileti) masa öne gelir ve Ferdium o hesaba geçer; klavye olduğu yerde
///   kalır. Masa zaten açıkken (Ferdium'da çalışılırken) başka hesaplara gelen iletiler hesabı DEĞİŞTİRMEZ.
/// - Ferdium'a tıklanınca ya da şeride basılınca masa açılır (şeritte Ferdium da öne alınır).
/// - Masa açıkken yan ekranda BAŞKA bir pencere öne gelince masa şeride iner. Ferdium'a bakıldıysa (ya da okunmamış
///   kalmadıysa) başka herhangi bir uygulamaya geçmek de yeter; bildirimle açılıp hiç bakılmadıysa masa hatırlatıcı
///   olarak açık kalır. Masanın dışına (başka uygulamanın penceresine ya da masaüstüne) TIKLAMAK ise bakılmış olsun
///   olmasın masayı her zaman indirir. Sabitlenmişse yalnız "Küçült" kapatır.
/// Sayılar "seviye"dir (bkz. `FerdiumHesap.seviye`): nokta rozeti de yeni ileti sayılır.
/// Ölçüldü: Ferdium GİZLİYKEN kenar çubuğu erişilebilirlikte güncellenmez (eski rozetler kalır), Dock rozeti güncellenir.
/// Bu yüzden Dock rozetinin artması da (kenar okunsa bile) yeni ileti sayılır; hesap o zaman masa açılınca bulunur.
public struct MasaKarari: Sendable {
    public enum Olay: Equatable, Sendable {
        /// Kenar çubuğundan hesap → seviye (okunamadıysa nil) ve Dock rozetinin seviyesi (okunamadıysa nil).
        case okunmamis([String: Int]?, toplam: Int?)
        case ferdiumOnde
        case seritTiklandi
        case baskaPencereOnde(yanEkranda: Bool)
        /// Kullanıcı masaya ait olmayan bir yere tıkladı (bkz. `TiklamaHedefi`).
        case disariTiklandi
        case kucult
        case ferdiumKapandi
    }

    public enum Eylem: Equatable, Sendable {
        /// `hesap`: Ferdium'un geçmesi gereken hesap (yalnız sakin haldeyken gelen yeni iletide).
        /// `bildirim`: yeni iletiyle açıldı (hesap bilinmiyorsa masa açılınca kenar çubuğundan bulunur).
        case calismaAc(neden: String, etkinlestir: Bool, hesap: String? = nil, bildirim: Bool = false)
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
                // En çok artan önce (eşitse ada göre): birden çok hesaba aynı anda ileti gelirse masa onunla açılır.
                artan = yeni.map { (ad: $0.key, fark: $0.value - (onceki[$0.key] ?? 0)) }.filter { $0.fark > 0 }
                    .sorted { $0.fark != $1.fark ? $0.fark > $1.fark : $0.ad < $1.ad }.map(\.ad)
            }
            // Dock rozeti de sinyaldir: Ferdium gizliyken kenar çubuğu bayat kalır.
            let toplamArtti = oncekiToplam != nil && yeniToplam != nil && (yeniToplam ?? 0) > (oncekiToplam ?? 0)
            guard !artan.isEmpty || toplamArtti else { return nil }
            sonBildirim = artan.first ?? sonBildirim
            guard bildirimdeAc, hal == .sakin else { return nil }
            hal = .calisma
            goruldu = false
            return .calismaAc(neden: artan.first.map { "yeni ileti: \($0)" } ?? "yeni ileti", etkinlestir: false, hesap: artan.first,
                              bildirim: true)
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
        case .disariTiklandi:
            guard hal == .calisma, !sabit else { return nil }
            hal = .sakin
            return .sakineDon(neden: "masa dışına tıklandı")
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

    /// Rozetleri tetiklemeden temel al: Ferdium görünürken okunan taze kenar (gizlenince yine bayatlayacak) yeni ileti
    /// sanılmasın diye masa kapanırken ve hesap bulunurken çağrılır.
    public mutating func tabanGuncelle(_ yeni: [String: Int]) { sayilar = yeni }

    /// Hesabı masa açılınca bulunan yeni ileti (Ferdium gizliyken kenar bayattı).
    public mutating func bildirimHesabi(_ ad: String) { sonBildirim = ad }

    /// Masa elle (ayar sayfası "Şimdi göster") açıldı.
    public mutating func elleAc() -> Eylem? {
        guard hal == .sakin else { return nil }
        hal = .calisma
        goruldu = true
        return .calismaAc(neden: "elle", etkinlestir: true)
    }
}
