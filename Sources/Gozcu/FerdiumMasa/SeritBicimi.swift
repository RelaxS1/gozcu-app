import SwiftUI

/// Hesap pencereciğinin biçimi: genişlik (Payda kartına bağlıyken kartınki) ve karta bağlı olup olmadığı.
@MainActor
final class SeritBicimi: ObservableObject {
    @Published var genislik: CGFloat = 290
    @Published var bagli = false
}
