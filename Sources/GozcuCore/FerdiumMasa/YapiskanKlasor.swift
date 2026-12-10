import Foundation

/// Hesaba yapışık klasör: her Ferdium hesabının bir kök klasörü vardır; gezinme kökün dışına çıkamaz.
/// Etkin hesap değişince o hesabın klasörüne atlar; hesapta en son kalınan alt klasör bu oturum boyunca hatırlanır.
public struct YapiskanKlasor: Sendable {
    public private(set) var hesap: String?
    public private(set) var kok: URL?
    public private(set) var konum: URL?
    private var sonKonum: [String: URL] = [:]

    public init() {}

    public mutating func hesabaGec(_ yeniHesap: String?, kok yeniKok: URL?) {
        if let hesap, let konum { sonKonum[hesap] = konum }
        hesap = yeniHesap
        kok = yeniKok?.standardizedFileURL
        guard let yeniHesap, let kok else { konum = nil; return }
        if let eski = sonKonum[yeniHesap], Self.icinde(eski, kok: kok), FileManager.default.fileExists(atPath: eski.path) {
            konum = eski
        } else {
            konum = kok
        }
    }

    /// Alt klasöre gir (kökün dışındaysa reddedilir).
    @discardableResult
    public mutating func ac(_ klasor: URL) -> Bool {
        guard let kok, Self.icinde(klasor, kok: kok) else { return false }
        var dizin: ObjCBool = false
        guard FileManager.default.fileExists(atPath: klasor.path, isDirectory: &dizin), dizin.boolValue else { return false }
        konum = klasor.standardizedFileURL
        return true
    }

    @discardableResult
    public mutating func yukari() -> Bool {
        guard let kok, let konum, konum.standardizedFileURL != kok else { return false }
        return ac(konum.deletingLastPathComponent())
    }

    public mutating func kokeDon() { konum = kok }

    /// Kökten bulunulan yere kadar klasörler (kırıntı yolu).
    public var yol: [URL] {
        guard let kok, var konum else { return [] }
        var sonuc: [URL] = []
        while Self.icinde(konum, kok: kok) {
            sonuc.insert(konum, at: 0)
            if konum.standardizedFileURL == kok { break }
            konum = konum.deletingLastPathComponent()
        }
        return sonuc
    }

    /// `url`, `kok` ya da altında mı (sembolik bağlantılar çözülerek; ".." ile kaçış olmaz).
    public static func icinde(_ url: URL, kok: URL) -> Bool {
        let a = url.standardizedFileURL.resolvingSymlinksInPath().pathComponents
        let b = kok.standardizedFileURL.resolvingSymlinksInPath().pathComponents
        return a.count >= b.count && Array(a.prefix(b.count)) == b
    }
}
