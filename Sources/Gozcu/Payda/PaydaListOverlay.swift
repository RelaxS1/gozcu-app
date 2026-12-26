import AppKit
import GozcuCore
import SwiftUI

/// Sohbet listesinin üstüne çizilen, tıklamayı geçiren işaret katmanı (yalnız sohbet uygulaması öndeyken).
@MainActor
final class PaydaListOverlay {
    private let bridge: PaydaBridge
    private var window: NSWindow?
    private var timer: Timer?
    private let model = ListOverlayModel()
    private let readQueue = DispatchQueue(label: "gozcu.payda.liste", qos: .userInitiated)
    private var reading = false

    init(bridge: PaydaBridge) { self.bridge = bridge }

    func start() {
        guard timer == nil else { return }
        timer = Timer.scheduledTimer(withTimeInterval: 0.7, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.refresh() }
        }
        timer?.tolerance = 0.2
    }

    func stop() {
        timer?.invalidate()
        timer = nil
        window?.orderOut(nil)
    }

    private func refresh() {
        guard bridge.settings.listBadgesEnabled, bridge.isReady, AXIsProcessTrusted(),
              let front = NSWorkspace.shared.frontmostApplication, let id = front.bundleIdentifier,
              bridge.chatApps[id] != nil else {
            window?.orderOut(nil)
            return
        }
        guard !reading else { return }
        reading = true
        // Erişilebilirlik okuması (~25 ms) ana iş parçacığını, dolayısıyla tuş dinleyicisini bekletmesin.
        readQueue.async { [weak self] in
            let result = ChatIdentityReader.listRows(front)
            DispatchQueue.main.async {
                guard let self else { return }
                self.reading = false
                self.apply(result, front: front)
            }
        }
    }

    private func apply(_ result: (window: CGRect, rows: [ChatListRow])?, front: NSRunningApplication) {
        guard timer != nil, bridge.settings.listBadgesEnabled, bridge.isReady,
              let result, !result.rows.isEmpty, NSWorkspace.shared.frontmostApplication == front else {
            window?.orderOut(nil)
            return
        }
        let people = result.rows.map { (row: $0, person: bridge.listPerson($0)) }
        bridge.requestListStatuses(people.compactMap { if case .key(let key) = $0.person { return key } else { return nil } })
        let badges: [ListBadge] = people.compactMap { row, person in
            let status: PaydaListStatus, lastRecordMs: Double?, id: String
            switch person {
            case .key(let key):
                guard let entry = bridge.listEntry(for: key) else { return nil }
                (status, lastRecordMs, id) = (entry.status, entry.lastRecordMs, key)
            case .unsaved: (status, lastRecordMs, id) = (.new, nil, row.nameKey ?? "")
            case .unknown: return nil
            }
            return ListBadge(id: "\(id)|\(Int(row.frame.minY))",
                             frame: row.frame.offsetBy(dx: -result.window.minX, dy: -result.window.minY),
                             status: status,
                             needsEntry: PaydaListStatus.needsEntry(rowTime: row.time, lastRecordMs: lastRecordMs),
                             end: row.badgeEnd)
        }
        if model.badges != badges { model.badges = badges }
        if badges.isEmpty { window?.orderOut(nil) }
        else { place(over: result.window) }
    }

    private func place(over axFrame: CGRect) {
        // Erişilebilirlik koordinatı (sol üst köken) → Cocoa (sol alt köken).
        let primaryHeight = NSScreen.screens.first?.frame.maxY ?? 0
        let frame = NSRect(x: axFrame.minX, y: primaryHeight - axFrame.maxY, width: axFrame.width, height: axFrame.height)
        if window == nil {
            let overlay = NSWindow(contentRect: frame, styleMask: [.borderless], backing: .buffered, defer: false)
            overlay.isOpaque = false
            overlay.backgroundColor = .clear
            overlay.hasShadow = false
            overlay.ignoresMouseEvents = true
            overlay.level = .floating
            overlay.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient, .ignoresCycle]
            overlay.contentView = NSHostingView(rootView: ListBadgesView(model: model))
            window = overlay
        }
        if window?.frame != frame { window?.setFrame(frame, display: true) }
        if let window, !window.isVisible { window.orderFrontRegardless() }
    }
}

struct ListBadge: Identifiable, Equatable {
    let id: String
    /// Pencereye göre (sol üst köken).
    let frame: CGRect
    let status: PaydaListStatus
    let needsEntry: Bool
    /// Etiketin bittiği yer (satırın solundan); nil ise satırın %81'i.
    var end: CGFloat?
}

@MainActor
final class ListOverlayModel: ObservableObject {
    @Published var badges: [ListBadge] = []
}

struct ListBadgesView: View {
    @ObservedObject var model: ListOverlayModel

    var body: some View {
        ZStack(alignment: .topLeading) {
            Color.clear
            ForEach(model.badges) { badge in
                // Sol kenarda ince şerit.
                RoundedRectangle(cornerRadius: 2).fill(color(badge.status))
                    .frame(width: 4, height: badge.frame.height - 16)
                    .offset(x: badge.frame.minX + 2, y: badge.frame.minY + 8)
                // Üst satırda, numara ile saat arasında (saat satırın sağ %18'inde kalır).
                HStack(spacing: 3) {
                    if badge.needsEntry {
                        Text("✎").font(.system(size: 10, weight: .heavy))
                            .frame(width: 17, height: 16)
                            .background(Color.purple, in: Capsule()).foregroundStyle(.white)
                    }
                    Text(badge.status.label).font(.system(size: 10, weight: .bold))
                        .padding(.horizontal, 6).padding(.vertical, 2)
                        .background(color(badge.status).opacity(0.92), in: Capsule()).foregroundStyle(.white)
                }
                .fixedSize()
                .frame(width: badge.frame.width * 0.40, alignment: .trailing)
                .offset(x: badge.frame.minX + (badge.end ?? badge.frame.width * 0.81) - badge.frame.width * 0.40, y: badge.frame.minY + 12)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .allowsHitTesting(false)
    }

    private func color(_ status: PaydaListStatus) -> Color {
        switch status {
        case .customer: return .green
        case .timeWaster: return .orange
        case .blockSuggested, .blocked, .fraud: return .red
        case .new: return .blue
        }
    }
}
