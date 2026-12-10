import CoreGraphics

/// Masa açıkken yapılan bir fare tıklamasının neye geldiği (saf mantık; pencere listesi dışarıdan verilir).
public enum TiklamaHedefi: Equatable, Sendable {
    /// Ferdium, Gözcü'nün panelleri (klasör, pencerecik, Payda kartı) ya da çeviri penceresi: masa açık kalır.
    case masa
    /// Menü çubuğu, Dock, bildirim balonu gibi normal katman dışındaki pencereler: masa açık kalır.
    case sistem
    /// Başka bir uygulamanın penceresi ya da masaüstü: masa şeride iner.
    case disari

    /// OtoTıklayıcı'nın yapay tıklamalarına koyduğu işaret (`RepeaterEventOutput.marker`, "OTOT").
    public static let otoTiklayiciIsareti: Int64 = 0x4F54_4F54

    /// Pencerenin kenarından bu kadar içerisi/dışarısı masaya sayılır (boyutlandırma tutamağı pencerenin biraz dışındadır).
    public static let kenarPayi: CGFloat = 8

    /// Yalnız kullanıcının kendi (donanım) tıklaması sayılır. Ölçüldü: fiziksel tıklamada kaynak süreç 0'dır; OtoTıklayıcı
    /// ve otomasyon araçlarının yapay olayları masayı kapatmaz.
    public static func kullaniciTiklamasi(kaynakPid: Int64, kullaniciVerisi: Int64) -> Bool {
        kaynakPid == 0 && kullaniciVerisi != otoTiklayiciIsareti
    }

    /// `pencereler` önden arkaya sıralıdır (CGWindowList düzeni, AX/CG koordinatları: sol üst köşe başlangıç).
    /// `ceviriCercevesi` bilinmiyorsa yan ekrandaki Safari penceresi çeviri penceresi sayılır.
    public static func belirle(nokta: CGPoint,
                               pencereler: [(pid: Int32, katman: Int, cerceve: CGRect, alfa: Double)],
                               ferdiumPid: Int32, kendiPid: Int32, safariPid: Int32?,
                               ceviriCercevesi: CGRect?, yanEkran: CGRect?) -> TiklamaHedefi {
        let gorunur = pencereler.filter { $0.alfa >= 0.01 && $0.cerceve.width > 0 && $0.cerceve.height > 0 }
        func ceviriMi(_ p: (pid: Int32, katman: Int, cerceve: CGRect, alfa: Double)) -> Bool {
            guard p.pid == safariPid, p.katman == 0 else { return false }
            if let c = ceviriCercevesi { return abs(c.minX - p.cerceve.minX) < 4 && abs(c.minY - p.cerceve.minY) < 4 }
            return yanEkran.map { $0.intersects(p.cerceve) } ?? false
        }
        func masaninMi(_ p: (pid: Int32, katman: Int, cerceve: CGRect, alfa: Double)) -> Bool {
            p.pid == ferdiumPid || p.pid == kendiPid || ceviriMi(p)
        }
        let ustSira = gorunur.firstIndex { $0.cerceve.contains(nokta) }
        // Tıklanan pencerenin önündeki bir masa penceresinin hemen dışına (boyutlandırma payı) yapılan tıklama masaya
        // sayılır. Önde oldukları için noktayı kendi çerçeveleri içermez: yalnız kenar halkası.
        let ondekiler = ustSira.map { gorunur[..<$0] } ?? gorunur[...]
        if ondekiler.contains(where: { masaninMi($0) && $0.cerceve.insetBy(dx: -kenarPayi, dy: -kenarPayi).contains(nokta) }) {
            return .masa
        }
        guard let ustSira else { return .disari }
        let ust = gorunur[ustSira]
        if masaninMi(ust) { return .masa }
        if ust.katman != 0 { return .sistem }
        return .disari
    }
}
