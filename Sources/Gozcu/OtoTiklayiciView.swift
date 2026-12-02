import AppKit
import Carbon.HIToolbox
import OtoTiklayiciKit
import SwiftUI

@MainActor
struct OtoTiklayiciView: View {
    @ObservedObject var controller: RepeaterController
    @ObservedObject var permissions: GozcuPermissions
    let openPermissions: () -> Void
    @State private var recording: Field?
    @State private var keyMonitor: Any?

    private enum Field: Equatable {
        case trigger, output

        var title: String {
            switch self {
            case .trigger: return "Başlatan tuş"
            case .output: return "Tekrarlanacak giriş"
            }
        }

        var mouseButtons: [Int] {
            switch self {
            case .trigger: return [2, 3, 4]
            case .output: return [0, 1, 2, 3, 4]
            }
        }
    }

    var body: some View {
        Form {
            Section {
                Toggle("Etkin", isOn: $controller.enabled)
                    .toggleStyle(.switch)
                LabeledContent("Durum") {
                    Text(status).foregroundStyle(.secondary)
                }
                if controller.isRepeating {
                    Button("Durdur") { controller.stopRepeating() }
                } else if !controller.permissionGranted {
                    Button("Gözcü İzinleri…", action: openPermissions)
                }
            }

            Section("Atama") {
                inputRow(.trigger, input: $controller.trigger)
                inputRow(.output, input: $controller.output)
                Button("Varsayılan atamaya dön") {
                    finishCapture()
                    controller.restoreDefaultAssignment()
                }
                .help("İleri yan tuşu ile sol tıklama")
            }

            Section("Tekrarlama") {
                Picker("Çalışma biçimi", selection: $controller.mode) {
                    Text("Basılı tut").tag(RepeaterMode.hold)
                    Text("Aç / kapa").tag(RepeaterMode.toggle)
                }
                .pickerStyle(.segmented)
                LabeledContent("Saniyedeki tekrar") {
                    HStack(spacing: 6) {
                        TextField("Saniyedeki tekrar", value: $controller.rate,
                                  format: .number.precision(.fractionLength(0...1)))
                            .textFieldStyle(.roundedBorder)
                            .multilineTextAlignment(.trailing)
                            .monospacedDigit()
                            .labelsHidden()
                            .frame(width: 64)
                        Stepper("Saniyedeki tekrar", value: $controller.rate, in: 1...100, step: 1)
                            .labelsHidden()
                    }
                }
            }
        }
        .formStyle(.grouped)
        .onDisappear(perform: finishCapture)
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didResignActiveNotification)) { _ in
            finishCapture()
        }
    }

    private var status: String {
        if controller.isRepeating { return "Tekrarlıyor" }
        if !controller.enabled { return "Kapalı" }
        if !controller.permissionGranted { return "Erişilebilirlik izni gerekli" }
        if !permissions.inputConnected { return "Gözcü giriş dinleyicisi bağlanıyor" }
        if !controller.isAvailable { return "Eski OtoTıklayıcı’yı kapat veya izni kontrol et" }
        return "Hazır"
    }

    private func inputRow(_ field: Field, input: Binding<RepeaterInput>) -> some View {
        LabeledContent(field.title) {
            if recording == field {
                HStack(spacing: 8) {
                    Text("Bir klavye tuşuna bas")
                        .foregroundStyle(.secondary)
                    Button("İptal", action: finishCapture)
                }
            } else {
                Menu {
                    Button("Klavye tuşu ata…") { beginCapture(field, input: input) }
                    Divider()
                    ForEach(field.mouseButtons, id: \.self) { button in
                        let choice = RepeaterInput.mouse(button)
                        Button {
                            finishCapture()
                            input.wrappedValue = choice
                        } label: {
                            if input.wrappedValue == choice {
                                Label(RepeaterInputLabel.display(choice), systemImage: "checkmark")
                            } else {
                                Text(RepeaterInputLabel.display(choice))
                            }
                        }
                    }
                } label: {
                    Text(RepeaterInputLabel.display(input.wrappedValue))
                }
                .accessibilityLabel(field.title)
                .accessibilityValue(RepeaterInputLabel.display(input.wrappedValue))
            }
        }
    }

    private func beginCapture(_ field: Field, input: Binding<RepeaterInput>) {
        finishCapture()
        controller.setCapturingKey(true)
        recording = field
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            guard !event.isARepeat else { return nil }
            if Int(event.keyCode) != kVK_Escape {
                input.wrappedValue = .key(event.keyCode)
            }
            finishCapture()
            return nil
        }
    }

    private func finishCapture() {
        guard recording != nil else { return }
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
        recording = nil
        controller.setCapturingKey(false)
    }
}
