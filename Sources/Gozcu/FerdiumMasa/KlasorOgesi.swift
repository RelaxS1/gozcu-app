import Foundation
import UniformTypeIdentifiers

/// Klasör panelinde bir dosya ya da alt klasör.
struct KlasorOgesi: Identifiable, Equatable {
    enum Tur: Equatable { case klasor, resim, video, diger }

    let url: URL
    let tur: Tur
    let degisme: Date

    var id: URL { url }
    var ad: String { url.lastPathComponent }
    var klasorMu: Bool { tur == .klasor }

    static func oku(_ url: URL) -> KlasorOgesi? {
        guard let degerler = try? url.resourceValues(forKeys: [.isDirectoryKey, .isPackageKey, .contentModificationDateKey, .contentTypeKey])
        else { return nil }
        let tur: Tur
        if degerler.isDirectory == true, degerler.isPackage != true {
            tur = .klasor
        } else if let tip = degerler.contentType, tip.conforms(to: .image) {
            tur = .resim
        } else if let tip = degerler.contentType, tip.conforms(to: .movie) || tip.conforms(to: .video) {
            tur = .video
        } else {
            tur = .diger
        }
        return KlasorOgesi(url: url, tur: tur, degisme: degerler.contentModificationDate ?? .distantPast)
    }
}
