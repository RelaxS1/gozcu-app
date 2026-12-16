import AppKit
import Combine
import CryptoKit
import GozcuCore

/// Sami Bot cihaz onayı yöneticisi: Sami hangi cihazların botu çalıştırabileceğini buradan
/// aç/kapa yapar. Onay = iCloud'daki imzalı `onay.json` içinde cihazın kimliği (ve süresi).
///
/// Gizli Ed25519 anahtarı login Keychain `com.sami.samibot.imza` (yedek
/// ~/.config/samibot/imza_gizli.key) — pakete GÖMÜLMEZ, yalnız imzalarken okunur. Botun
/// gömülü AÇIK anahtarı bu imzayı doğrular; onay kesilince botlar ≤120 sn içinde durur.
@MainActor
final class SamiBotController: ObservableObject {
    @Published private(set) var cihazlar: [SamiCihaz] = []
    @Published private(set) var denemeler: [SamiDeneme] = []
    @Published private(set) var buCihazId = ""
    @Published private(set) var guncelleme = 0
    /// Dosyadaki imza gömülü açık anahtarla doğrulanıyor mu? nil = dosya yok.
    @Published private(set) var imzaGecerli: Bool?
    @Published private(set) var anahtarVar = false
    @Published private(set) var busy = false
    @Published private(set) var mesaj = ""
    @Published private(set) var hata = ""

    /// Botun gömülü açık anahtarı (gizli eş yalnız bu Mac'te). Kendi imzamızı doğrulamak için.
    private static let acikAnahtarB64 = "lnVdcwowcMjlZuJsWDXt2wVKoEnYY0o+mB3Ev5IDiZo="

    private var yedekAnahtar: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".config/samibot/imza_gizli.key")
    }

    var buCihazKayitli: SamiCihaz? { cihazlar.first { $0.id == buCihazId } }
    var buCihazOnayli: Bool { buCihazKayitli?.gecerli() ?? false }

    /// Varsayılan cihaz adı: Mac'in bilgisayar adı.
    var buCihazVarsayilanAd: String {
        let ad = Host.current().localizedName ?? ProcessInfo.processInfo.hostName
        return ad.isEmpty ? "Mac" : ad
    }

    func yukle() {
        buCihazId = SamiOnay.cihazKimligi()
        denemeler = SamiOnay.denemeleriOku()
        anahtarVar = gizliAnahtarB64() != nil
        guard let data = try? Data(contentsOf: SamiOnay.icloudURL),
              let (belge, imza) = SamiOnay.belgeyiAyristir(data) else {
            cihazlar = []
            guncelleme = 0
            imzaGecerli = nil
            return
        }
        cihazlar = belge.cihazlar
        guncelleme = belge.guncelleme
        imzaGecerli = dogrula(belge: belge, imzaB64: imza)
    }

    /// Bu Mac'i onayla (süresiz ya da gün sınırlı).
    func buCihaziOnayla(isim: String, gun: Int) {
        let kimlik = buCihazId.isEmpty ? SamiOnay.cihazKimligi() : buCihazId
        guard !kimlik.isEmpty else { hata = "Bu cihazın kimliği (IOPlatformUUID) okunamadı."; return }
        onayla(id: kimlik, isim: isim, gun: gun)
    }

    /// Bir cihazı onayla: listeden eskisini çıkar, yenisini ekle, imzala, iCloud'a yaz.
    func onayla(id: String, isim: String, gun: Int) {
        let temizId = id.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !temizId.isEmpty else { hata = "Cihaz kimliği boş olamaz."; return }
        let ad = isim.trimmingCharacters(in: .whitespacesAndNewlines)
        let bitis = gun > 0 ? Int(Date().timeIntervalSince1970) + gun * 86_400 : 0
        var yeni = cihazlar.filter { $0.id != temizId }
        yeni.append(SamiCihaz(id: temizId, isim: ad.isEmpty ? "cihaz" : ad, bitis: bitis))
        if imzalaVeYaz(yeni) {
            mesaj = "Onaylandı: \(ad.isEmpty ? temizId : ad)" + (gun > 0 ? " — \(gun) gün" : " — süresiz")
        }
    }

    /// Bir cihazın onayını kaldır: listeden çıkar, yeniden imzala, iCloud'a yaz.
    /// Bot bir sonraki denetiminde (≤120 sn) durur.
    func kaldir(_ id: String) {
        let kalan = cihazlar.filter { $0.id != id }
        guard kalan.count != cihazlar.count else { return }
        if imzalaVeYaz(kalan) {
            mesaj = "Kaldırıldı. O cihazdaki bot 2 dakika içinde durur."
        }
    }

    // MARK: - İmzalama ve yazma

    private func imzalaVeYaz(_ cihazlar: [SamiCihaz]) -> Bool {
        busy = true
        defer { busy = false }
        hata = ""
        guard let b64 = gizliAnahtarB64(), let raw = Data(base64Encoded: b64) else {
            hata = "Gizli imza anahtarı bulunamadı (Keychain: com.sami.samibot.imza)."
            return false
        }
        do {
            let priv = try Curve25519.Signing.PrivateKey(rawRepresentation: raw)
            let belge = SamiOnayBelge(surum: 1, cihazlar: cihazlar,
                                      guncelleme: Int(Date().timeIntervalSince1970))
            let imza = try priv.signature(for: SamiOnay.kanonikGovde(belge))
            let imzaB64 = imza.base64EncodedString()
            let veri = try SamiOnay.dosyaVerisi(belge, imzaB64: imzaB64)
            let hedef = SamiOnay.icloudURL
            try FileManager.default.createDirectory(at: hedef.deletingLastPathComponent(),
                                                    withIntermediateDirectories: true)
            try veri.write(to: hedef, options: .atomic)
            self.cihazlar = belge.cihazlar
            self.guncelleme = belge.guncelleme
            self.imzaGecerli = dogrula(belge: belge, imzaB64: imzaB64)
            return true
        } catch {
            hata = "İmzalama/yazma başarısız: \(error.localizedDescription)"
            return false
        }
    }

    /// İmzayı gömülü açık anahtarla doğrula (botun yaptığının aynısı) — kendi dosyamızın
    /// bot tarafından kabul edileceğini UI'da gösterir.
    private func dogrula(belge: SamiOnayBelge, imzaB64: String?) -> Bool {
        guard let imzaB64, let imza = Data(base64Encoded: imzaB64),
              let pubRaw = Data(base64Encoded: Self.acikAnahtarB64),
              let pub = try? Curve25519.Signing.PublicKey(rawRepresentation: pubRaw) else { return false }
        return pub.isValidSignature(imza, for: SamiOnay.kanonikGovde(belge))
    }

    /// Gizli anahtar base64: önce Keychain (`security` CLI, python ile aynı), sonra yedek dosya.
    private func gizliAnahtarB64() -> String? {
        let r = Shell.run("/usr/bin/security",
                          ["find-generic-password", "-s", "com.sami.samibot.imza", "-w"])
        let kc = r.out.trimmingCharacters(in: .whitespacesAndNewlines)
        if r.ok, !kc.isEmpty { return kc }
        if let f = try? String(contentsOf: yedekAnahtar, encoding: .utf8) {
            let t = f.trimmingCharacters(in: .whitespacesAndNewlines)
            if !t.isEmpty { return t }
        }
        return nil
    }
}
