import AppKit
import SwiftUI

/// Görsel doğrulama için ayarları ve arka plan motorlarını başlatmadan aynı kabuğu çizer.
@MainActor
enum ToolboxPreview {
    static func write(_ path: String) -> Bool {
        let layout = ToolboxStyle.layout
        let host = NSHostingView(rootView:
            HStack(spacing: 0) {
                ToolboxSidebar(selected: .home, open: { _ in }, version: Updater.currentVersion) { EmptyView() }
                    .frame(width: CGFloat(layout.sidebarWidth))
                ToolboxStyle.border.frame(width: 1)
                HomeView(open: { _ in })
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .background(ToolboxStyle.canvas)
            }
            .frame(width: CGFloat(layout.windowWidth), height: CGFloat(layout.windowHeight))
            .environment(\.colorScheme, .dark)
        )
        host.appearance = NSAppearance(named: .darkAqua)
        host.frame = NSRect(origin: .zero, size: NSSize(width: layout.windowWidth, height: layout.windowHeight))
        let window = NSWindow(contentRect: host.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = host
        host.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.2))
        WindowSnapshot.write(window: window, name: "araç kutusu", statusFrame: nil, to: path)
        return FileManager.default.fileExists(atPath: path)
    }
}
