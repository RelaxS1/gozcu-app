import SwiftUI
import VideoKirpiciKit

/// Araç penceresi: ortak kenar çubuğu ve seçili aracın yerel içeriği.
@MainActor
struct ToolHubView: View {
    @ObservedObject var hub: ToolHub

    var body: some View {
        HStack(spacing: 0) {
            HubSidebar(hub: hub, permissions: hub.permissions)
                .frame(width: CGFloat(ToolboxStyle.layout.sidebarWidth))
            ToolboxStyle.border.frame(width: 1)
            content
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(ToolboxStyle.canvas)
        }
        .preferredColorScheme(.dark)
        .ignoresSafeArea(.container, edges: .top)
    }

    @ViewBuilder private var content: some View {
        switch hub.section {
        case .home:
            HomeView { hub.section = $0 }
        case .awake:
            KeepAwakePage()
        case .tasks:
            VStack(alignment: .leading, spacing: 14) {
                PageHeader(section: .tasks).padding(.horizontal, Theme.pagePadding).padding(.top, Theme.pagePadding)
                RootView(store: hub.store, embedded: true)
                    .card(padding: 10)
                    .padding([.horizontal, .bottom], Theme.pagePadding)
            }
        case .translation:
            TranslationPage(hub: hub)
        case .video:
            VStack(alignment: .leading, spacing: 0) {
                PageHeader(section: .video).padding(Theme.pagePadding)
                ToolboxStyle.border.frame(width: 1)
                hub.video.makeContentView()
            }
        case .replies:
            ReadyRepliesView(replies: hub.replies, permissions: hub.permissions,
                             openPermissions: { hub.section = .permissions }, selection: $hub.replySelection)
        case .repeater:
            VStack(alignment: .leading, spacing: 6) {
                PageHeader(section: .repeater) { RepeaterStatusPill(controller: hub.repeater) }
                    .padding([.horizontal, .top], Theme.pagePadding)
                OtoTiklayiciView(controller: hub.repeater, permissions: hub.permissions,
                                 openPermissions: { hub.section = .permissions })
                    .scrollContentBackground(.hidden)
                    .padding(.horizontal, Theme.pagePadding - 20)
            }
        case .access:
            AccessView(controller: hub.access)
        case .payda:
            PaydaPage(bridge: hub.payda, replies: hub.replies, openForm: { hub.paydaPanels.openForm($0) },
                      openVoice: { hub.paydaPanels.openVoice() })
        case .sentence:
            SentenceToolPage()
        case .samibot:
            SamiBotView(controller: hub.samibot)
        case .complaints:
            ComplaintTrackerPage(tracker: hub.complaints)
        case .general:
            GeneralToolPage(store: hub.store)
        case .permissions:
            VStack(alignment: .leading, spacing: 6) {
                PageHeader(section: .permissions).padding([.horizontal, .top], Theme.pagePadding)
                PermissionsView(permissions: hub.permissions)
                    .scrollContentBackground(.hidden)
                    .padding(.horizontal, Theme.pagePadding - 20)
            }
        }
    }
}
