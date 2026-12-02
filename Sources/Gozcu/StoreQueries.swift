import Foundation
import GozcuCore

extension Store {
    private var trimmedQuery: String { query.trimmingCharacters(in: .whitespaces) }

    func arranged(_ groups: [ProcGroup]) -> [ProcGroup] {
        let search = trimmedQuery
        let list = search.isEmpty ? groups : groups.filter {
            $0.name.localizedCaseInsensitiveContains(search) || $0.detail.localizedCaseInsensitiveContains(search)
        }
        return list.sorted { a, b in
            switch sort {
            case .memory: if a.memBytes != b.memBytes { return a.memBytes > b.memBytes }
            case .cpu: if a.cpu != b.cpu { return a.cpu > b.cpu }
            case .gpu: if a.gpu != b.gpu { return a.gpu > b.gpu }
            }
            if a.memBytes != b.memBytes { return a.memBytes > b.memBytes }
            return a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending
        }
    }

    func items(in section: SystemItem.Section) -> [SystemItem] {
        let search = trimmedQuery
        return systemItems.filter {
            $0.section == section && (search.isEmpty || $0.title.localizedCaseInsensitiveContains(search)
                || $0.detail.localizedCaseInsensitiveContains(search))
        }
    }

    func actions(for item: SystemItem) -> [SysAction] {
        var a: [SysAction] = item.isNew ? [.acknowledge] : []
        switch item.payload {
        case .launch(let li):
            if li.state == .blocked { a.append(.allow) } else if !item.isNew { a.append(.block) }
            a.append(.remove)
        case .dns(let service, _):
            a.append(service.isEmpty ? .openSettings : .resetDNS)
        case .proxy: a.append(.proxyOff)
        case .vpn(let v): a.append(v.connected ? .vpnDisconnect : .openSettings)
        case .hosts, .resolverFile: a.append(.reveal)
        case .sysext: a.append(.openSettings)
        }
        return a
    }

    func menuActions(for item: SystemItem) -> [SysAction] {
        switch item.payload {
        case .launch(let entry):
            return item.isNew && entry.state != .blocked ? [.block, .reveal] : [.reveal]
        case .dns(let service, _) where !service.isEmpty:
            return [.openSettings]
        case .vpn(let service) where service.connected:
            return [.openSettings]
        default:
            return []
        }
    }
}
