import SwiftUI

/// Araç sayfası başlığı: simge, ad, açıklama ve sağda isteğe bağlı durum.
struct PageHeader<Trailing: View>: View {
    let section: HubSection
    @ViewBuilder var trailing: () -> Trailing

    var body: some View {
        HStack(alignment: .center, spacing: 14) {
            ToolIcon(symbol: section.symbol, tint: section.tint, size: 40)
            VStack(alignment: .leading, spacing: 3) {
                Text(section.title).font(.system(size: 22, weight: .bold, design: .rounded))
                if let detail = section.detail {
                    Text(detail).font(.callout).foregroundStyle(.secondary).lineLimit(2)
                }
            }
            Spacer(minLength: 12)
            trailing()
        }
    }
}

extension PageHeader where Trailing == EmptyView {
    init(section: HubSection) { self.init(section: section, trailing: { EmptyView() }) }
}
