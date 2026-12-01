import Foundation

struct Toast: Equatable {
    enum Kind { case ok, warn, error }
    let text: String
    let kind: Kind
    let id = UUID()
}

struct Confirm: Identifiable {
    let id = UUID()
    let title: String
    let message: String
    let action: String
    let destructive: Bool
    let run: () -> Void
}

enum SysAction: Hashable {
    case acknowledge, allow, block, remove, resetDNS, proxyOff, vpnDisconnect, reveal, openSettings

    var title: String {
        switch self {
        case .acknowledge, .allow: return "İzin ver"
        case .block: return "Engelle"
        case .remove: return "Kaldır"
        case .resetDNS: return "Sıfırla"
        case .proxyOff: return "Kapat"
        case .vpnDisconnect: return "Bağlantıyı kes"
        case .reveal: return "Göster"
        case .openSettings: return "Ayarlar"
        }
    }

    var help: String {
        switch self {
        case .acknowledge: return "Bu öğeyi tanıdığınızı onaylayın; YENİ işareti kalkar"
        case .allow: return "Engeli kaldır ve yeniden başlat"
        case .block: return "Durdur ve açılışta başlamasını engelle (geri alınabilir)"
        case .remove: return "Başlangıç kaydını kaldır (Kaldırılanlar'dan geri alınabilir)"
        case .resetDNS: return "Elle girilmiş DNS'i sil, otomatiğe dön (geri alınabilir)"
        case .proxyOff: return "Vekil sunucuyu tüm ağ servislerinde kapat"
        case .vpnDisconnect: return "VPN bağlantısını kes"
        case .reveal: return "Finder'da göster"
        case .openSettings: return "Sistem Ayarları'nda aç"
        }
    }

    var destructive: Bool { self == .remove }
}
