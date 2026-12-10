import Foundation

/// Yalnız sınama: sahte Ferdium'un Dock rozeti (masa kuyruğundan okunur, sınamadan yazılır).
final class SahteDock: @unchecked Sendable {
    private let kilit = NSLock()
    private var deger = ""

    func oku() -> String? { kilit.withLock { deger } }
    func yaz(_ yeni: String) { kilit.withLock { deger = yeni } }
}
