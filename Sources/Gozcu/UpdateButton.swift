import SwiftUI

/// Sahip (2026-12-25): güncelleme arka planda sessizce kurulur, düğmeye basmak gerekmez. Düğme yalnız sessiz kurulum olmadıysa
/// kartın üst çizgisinde (küçük) ve ana pencerenin sol üstünde (geniş) görünür; Genel sayfasında hep durur (`always`).
struct UpdateButton: View {
    @ObservedObject var updater = Updater.shared
    var compact = false
    var always = false

    var body: some View {
        if let update = updater.available, always || updater.busy || updater.needsClick {
            Button { updater.installFromButton() } label: {
                if compact {
                    Label(updater.busy ? "Güncelleniyor…" : "Güncelle", systemImage: "arrow.down.circle.fill")
                        .font(.caption2.weight(.bold))
                } else {
                    Label(updater.busy ? "Güncelleniyor…" : "Güncelle · \(update.version)", systemImage: "arrow.down.circle.fill")
                        .font(.callout.weight(.semibold)).lineLimit(1).minimumScaleFactor(0.8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .buttonStyle(UpdateButtonStyle(compact: compact))
            .disabled(updater.busy)
            .help("Gözcü \(update.version) yayımlandı. Tıkla: indirir, doğrular, kapatıp yenisini açar (birkaç saniye).")
        }
    }
}

/// Odaksız kart panelinde sistem düğmeleri griye döner: renk elle (turuncu dolu).
struct UpdateButtonStyle: ButtonStyle {
    var compact: Bool
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .foregroundStyle(.white)
            .padding(.horizontal, compact ? 7 : 10).padding(.vertical, compact ? 2 : 7)
            .background(Color.orange.opacity(configuration.isPressed ? 0.75 : 1),
                        in: RoundedRectangle(cornerRadius: compact ? 7 : 9, style: .continuous))
    }
}

/// Sahip (2026-12-03): gerekli izinler eksikse Güncelle düğmesinin olduğu yerde "Gözcü'ye … izni ver" düğmesi görünsün.
/// Tıklayınca macOS izni sorar / ilgili Sistem Ayarları bölümünü açar. İzin verilince kendiliğinden kaybolur.
struct PermissionPrompts: View {
    @ObservedObject var permissions: GozcuPermissions

    var body: some View {
        let missing = GozcuPermissions.Permission.allCases.filter { !permissions.isGranted($0) }
        if !missing.isEmpty {
            VStack(alignment: .leading, spacing: 6) {
                ForEach(missing, id: \.self) { permission in
                    Button { permissions.request(permission) } label: {
                        Label("Gözcü’ye \(permission.title) izni ver", systemImage: "lock.shield.fill")
                            .font(.callout.weight(.semibold)).lineLimit(1).minimumScaleFactor(0.75)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .buttonStyle(PermissionButtonStyle(color: permission == .accessibility ? .red : .orange))
                    .help("\(permission.purpose) için gerekli. Tıkla: macOS sorar ya da Sistem Ayarları açılır; Gözcü’yü listede aç.")
                }
            }
        }
    }
}

struct PermissionButtonStyle: ButtonStyle {
    var color: Color
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .foregroundStyle(.white)
            .padding(.horizontal, 10).padding(.vertical, 7)
            .background(color.opacity(configuration.isPressed ? 0.75 : 1), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
    }
}
