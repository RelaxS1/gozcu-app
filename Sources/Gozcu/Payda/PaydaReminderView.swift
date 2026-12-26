import SwiftUI
import GozcuCore

/// Notlu hatırlatma: açık sohbetin müşterisine (Payda `setReminder`). Bildirim yalnız ekleyene gelir.
@MainActor
struct PaydaReminderView: View {
    @ObservedObject var bridge: PaydaBridge
    let close: () -> Void

    @State private var note = "Tekrar yaz"
    @State private var due = ReminderPreset.tomorrow.due(from: Date())
    @FocusState private var focused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                ToolIcon(symbol: "alarm.fill", tint: .orange, size: 28)
                VStack(alignment: .leading, spacing: 1) {
                    Text("Hatırlatma").font(.title3.weight(.semibold))
                    Text([TelegramID.display(bridge.currentChat?.phone), bridge.account(for: bridge.currentChat)].compactMap { $0 }.joined(separator: " · "))
                        .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                }
            }
            TextField("Not", text: $note).textFieldStyle(.roundedBorder).focused($focused)
            HStack(spacing: 6) {
                ForEach(ReminderPreset.allCases, id: \.self) { preset in
                    Button(preset.label) { due = preset.due(from: Date()) }.controlSize(.small)
                }
            }
            DatePicker("Zaman", selection: $due, in: Date()..., displayedComponents: [.date, .hourAndMinute])
            Text("Vakti gelince yalnız sana bildirim gelir; ekip görmez.").font(.caption).foregroundStyle(.secondary)
            if !bridge.message.isEmpty { Text(bridge.message).font(.caption).foregroundStyle(.secondary) }
            HStack {
                Spacer()
                Button("Vazgeç", action: close).keyboardShortcut(.cancelAction)
                Button("Hatırlat") { Task { if await bridge.addReminder(due: due, note: note) { close() } } }
                    .buttonStyle(.borderedProminent).tint(.orange)
                    .keyboardShortcut(.defaultAction)
                    .disabled(bridge.busy)
            }
        }
        .padding(20)
        .frame(width: 440)
        .onAppear { bridge.message = ""; focused = true }
    }
}
