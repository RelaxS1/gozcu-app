import SwiftUI

struct ComplaintAccountsView: View {
    @ObservedObject var tracker: ComplaintTrackerStore
    @Environment(\.dismiss) private var dismiss
    @State private var address = ""
    @State private var error = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("Gönderen hesaplar").font(.system(size: 18, weight: .semibold))
                Spacer()
                Button("Tamam") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            HStack {
                TextField("E-posta adresi", text: $address, prompt: Text("ad@proton.me"))
                    .textFieldStyle(.roundedBorder)
                    .onSubmit(add)
                Button("Ekle", action: add).buttonStyle(.borderedProminent).tint(HubSection.complaints.tint)
            }
            if !error.isEmpty { Text(error).font(.system(size: 12)).foregroundStyle(.red) }
            List {
                ForEach(tracker.accounts, id: \.self) { account in
                    HStack {
                        Label(account, systemImage: "envelope")
                        Spacer()
                        Button("Sil", systemImage: "trash") { tracker.removeAccount(account) }
                            .labelStyle(.iconOnly).buttonStyle(.borderless).foregroundStyle(.secondary)
                    }
                }
            }
            .listStyle(.inset)
        }
        .padding(20)
        .frame(width: 440, height: 420)
    }

    private func add() {
        guard tracker.addAccount(address) else {
            error = "Geçerli ve eklenmemiş bir e-posta adresi yaz."
            return
        }
        address = ""
        error = ""
    }
}
