import AppKit
import GozcuCore

/// Klasör panelinin durumu: Ferdium'da açık hesaba yapışık klasör, içindekiler ve seçim.
/// Klasör değişince (dosya eklenip silinince) içerik kendiliğinden tazelenir.
@MainActor
final class KlasorGezgini: ObservableObject {
    @Published private(set) var klasor = YapiskanKlasor()
    @Published private(set) var ogeler: [KlasorOgesi] = []
    @Published var secili: URL?
    @Published var onizleme: URL?
    @Published private(set) var bilgi: String?
    private var izleyici: DispatchSourceFileSystemObject?
    private var bilgiSilme: DispatchWorkItem?

    var hesap: String? { klasor.hesap }
    var konum: URL? { klasor.konum }

    func hesabaGec(_ hesap: String?, kok: URL?) {
        guard hesap != klasor.hesap || kok?.standardizedFileURL != klasor.kok else { return }
        klasor.hesabaGec(hesap, kok: kok)
        secili = nil
        onizleme = nil
        yenile()
    }

    func ac(_ url: URL) {
        guard klasor.ac(url) else { return }
        secili = nil
        yenile()
    }

    func yukari() {
        guard klasor.yukari() else { return }
        yenile()
    }

    func kokeDon() {
        klasor.kokeDon()
        yenile()
    }

    /// Windows Gezgini'ndeki "Geri": önceki klasör (yoksa üst klasör).
    func geri() {
        guard klasor.geri() else { return }
        secili = nil
        onizleme = nil
        yenile()
    }

    func yenile() {
        izleyici?.cancel()
        izleyici = nil
        guard let konum = klasor.konum else { ogeler = []; return }
        let icerik = (try? FileManager.default.contentsOfDirectory(at: konum, includingPropertiesForKeys: nil,
                                                                   options: [.skipsHiddenFiles])) ?? []
        ogeler = icerik.compactMap(KlasorOgesi.oku).sorted { a, b in
            if a.klasorMu != b.klasorMu { return a.klasorMu }
            return a.ad.localizedStandardCompare(b.ad) == .orderedAscending
        }
        if let secili, !ogeler.contains(where: { $0.url == secili }) { self.secili = nil }
        izle(konum)
    }

    /// Klasöre dosya eklenince/silinince tazele (yalnız bulunulan klasör izlenir).
    private func izle(_ konum: URL) {
        let fd = open(konum.path, O_EVTONLY)
        guard fd >= 0 else { return }
        let kaynak = DispatchSource.makeFileSystemObjectSource(fileDescriptor: fd, eventMask: [.write, .rename, .delete], queue: .main)
        kaynak.setEventHandler { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.klasor.konum == konum else { return }
                self.yenile()
            }
        }
        kaynak.setCancelHandler { close(fd) }
        kaynak.resume()
        izleyici = kaynak
    }

    /// Dosyayı panoya koyar: WhatsApp'ta ⌘V ile eklenir.
    func kopyala(_ url: URL, pano: NSPasteboard = .general) {
        pano.clearContents()
        pano.writeObjects([url as NSURL])
        goster("Kopyalandı: \(url.lastPathComponent) · sohbette ⌘V")
    }

    func finderdaGoster(_ url: URL) { NSWorkspace.shared.activateFileViewerSelecting([url]) }

    func varsayilanlaAc(_ url: URL) { NSWorkspace.shared.open(url) }

    /// Panele bırakılan dosyaları bulunulan klasöre KOPYALAR (taşımaz); ad çakışırsa "ad 2.uzantı".
    @discardableResult
    func ekle(_ urller: [URL]) -> Int {
        guard let konum = klasor.konum else { return 0 }
        var eklenen = 0
        // Panelin kendisinden sürüklenip yine aynı klasöre bırakılan dosya kopyalanmaz.
        for kaynak in urller where kaynak.isFileURL
            && kaynak.deletingLastPathComponent().standardizedFileURL != konum.standardizedFileURL {
            var hedef = konum.appendingPathComponent(kaynak.lastPathComponent)
            var sayac = 2
            let govde = kaynak.deletingPathExtension().lastPathComponent
            let uzanti = kaynak.pathExtension
            while FileManager.default.fileExists(atPath: hedef.path) {
                hedef = konum.appendingPathComponent(uzanti.isEmpty ? "\(govde) \(sayac)" : "\(govde) \(sayac).\(uzanti)")
                sayac += 1
            }
            if (try? FileManager.default.copyItem(at: kaynak, to: hedef)) != nil { eklenen += 1 }
        }
        if eklenen > 0 { goster("\(eklenen) dosya bu klasöre kopyalandı") }
        yenile()
        return eklenen
    }

    /// Önizlemede önceki/sonraki dosya (klasörler atlanır).
    func komsu(_ yon: Int) {
        let dosyalar = ogeler.filter { !$0.klasorMu }
        guard let onizleme, let i = dosyalar.firstIndex(where: { $0.url == onizleme }), !dosyalar.isEmpty else { return }
        let yeni = dosyalar[(i + yon + dosyalar.count) % dosyalar.count].url
        self.onizleme = yeni
        secili = yeni
    }

    private func goster(_ metin: String) {
        bilgi = metin
        bilgiSilme?.cancel()
        let is_ = DispatchWorkItem { [weak self] in MainActor.assumeIsolated { self?.bilgi = nil } }
        bilgiSilme = is_
        DispatchQueue.main.asyncAfter(deadline: .now() + 3, execute: is_)
    }
}
