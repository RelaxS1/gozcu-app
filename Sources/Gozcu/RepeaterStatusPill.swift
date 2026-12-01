import OtoTiklayiciKit
import SwiftUI

/// OtoTıklayıcı'nın canlı durumu (başlıkta).
@MainActor
struct RepeaterStatusPill: View {
    @ObservedObject var controller: RepeaterController

    var body: some View {
        if !controller.enabled {
            StatusPill(text: "Kapalı", kind: .off)
        } else if !controller.permissionGranted {
            StatusPill(text: "İzin gerekli", kind: .warning)
        } else if controller.isRepeating {
            StatusPill(text: "Tıklıyor", kind: .info)
        } else {
            StatusPill(text: "Hazır · \(Int(controller.rate)) tık/sn", kind: .ok)
        }
    }
}
