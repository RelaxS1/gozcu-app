import SwiftUI
import GozcuCore

/// Engelle / Dolandırıcı olarak işaretle / Engeli kaldır — Payda `blockCustomer`. Numara bazında, TÜM hesaplarda geçerli.
@MainActor
struct PaydaBlockView: View {
    @ObservedObject var bridge: PaydaBridge
    let mode: PaydaBlockMode
    let close: () -> Void

    @State private var note = ""
    @FocusState private var focused: Bool

    private var phone: String? { bridge.currentChat?.phone }

    private var title: String {
        switch mode {
        case .fraud: return "Dolandırıcı olarak işaretle"
        case .block: return "Engelle"
        case .unblock: return "Engeli kaldır"
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                ToolIcon(symbol: mode == .unblock ? "hand.raised.slash.fill" : "exclamationmark.shield.fill",
                         tint: mode == .unblock ? .blue : .red, size: 28)
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.title3.weight(.semibold))
                    Text(TelegramID.display(phone) ?? bridge.currentChat?.unreadTitle ?? "Numara okunamadı").font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                }
            }
            switch mode {
            case .fraud:
                Text("Bu müşteri Payda’da DOLANDIRICI olarak işaretlenir ve TÜM hesaplarda engellenir. Ekipten kim bu müşteriyle yazışırsa kartında kırmızı “DOLANDIRICI” görür.")
                    .font(.callout).fixedSize(horizontal: false, vertical: true)
            case .block:
                Text("Bu müşteri TÜM hesaplarda engellenir; başka hesaptan yazarsa da kartta ENGELLİ görünür.")
                    .font(.callout).fixedSize(horizontal: false, vertical: true)
            case .unblock:
                Text("Engel (ve varsa Dolandırıcı işareti) kaldırılır. Payda bunu yalnız yönetici ve ortağa izin verir.")
                    .font(.callout).fixedSize(horizontal: false, vertical: true)
            }
            if mode != .unblock {
                TextField(mode == .fraud ? "Ne yaptı? (ör. sahte dekont, para gelmedi)" : "Neden? (kısa not — tüm ekip görür)", text: $note)
                    .textFieldStyle(.roundedBorder).focused($focused)
            }
            if !bridge.message.isEmpty { Text(bridge.message).font(.caption).foregroundStyle(.secondary) }
            HStack {
                Spacer()
                Button("Vazgeç", action: close).keyboardShortcut(.cancelAction)
                Button(mode == .fraud ? "Dolandırıcı olarak işaretle" : title) {
                    guard let phone else { return }
                    Task {
                        if await bridge.setBlock(phone: phone, block: mode != .unblock, fraud: mode == .fraud, note: note) { close() }
                    }
                }
                .buttonStyle(.borderedProminent).tint(mode == .unblock ? .blue : .red)
                .keyboardShortcut(.defaultAction)
                .disabled(bridge.busy || phone == nil)
            }
        }
        .padding(20)
        .frame(width: 440)
        .onAppear { bridge.message = ""; focused = true }
    }
}
