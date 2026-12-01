import Foundation

/// Kaldırılan bir öğenin geri alma kaydı.
public struct RemovedRecord: Codable, Identifiable, Equatable {
    public enum Kind: String, Codable { case launch, dns }

    public var id: String
    public var kind: Kind
    public var title: String
    public var date: Date
    // launch
    public var label: String?
    public var originalPath: String?
    public var storedPath: String?
    public var domain: LaunchDomain?
    // dns
    public var service: String?
    public var servers: [String]?

    public init(id: String, kind: Kind, title: String, date: Date, label: String? = nil,
                originalPath: String? = nil, storedPath: String? = nil, domain: LaunchDomain? = nil,
                service: String? = nil, servers: [String]? = nil) {
        self.id = id
        self.kind = kind
        self.title = title
        self.date = date
        self.label = label
        self.originalPath = originalPath
        self.storedPath = storedPath
        self.domain = domain
        self.service = service
        self.servers = servers
    }
}

/// Gözcü'nün kendi durumu: onaylanmış öğeler + kaldırılanlar. Kullanıcının başka
/// hiçbir ayar dosyasına dokunmaz.
public final class StateStore {
    struct Disk: Codable {
        var baselineDone = false
        var acknowledged: [String] = []
        var removed: [RemovedRecord] = []
    }

    public let directory: URL
    private var disk = Disk()

    public static var defaultDirectory: URL {
        if let override = ProcessInfo.processInfo.environment["GOZCU_VERI"], !override.isEmpty {
            return URL(fileURLWithPath: override, isDirectory: true)
        }
        let base = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return base.appendingPathComponent("Gozcu", isDirectory: true)
    }

    public init(directory: URL = StateStore.defaultDirectory) {
        self.directory = directory
        load()
    }

    private var file: URL { directory.appendingPathComponent("durum.json") }
    public var removedDirectory: URL { directory.appendingPathComponent("Kaldirilanlar", isDirectory: true) }

    public var baselineDone: Bool { disk.baselineDone }
    public var removed: [RemovedRecord] { disk.removed }

    public func load() {
        guard let data = try? Data(contentsOf: file) else { return }
        let dec = JSONDecoder()
        dec.dateDecodingStrategy = .iso8601
        if let d = try? dec.decode(Disk.self, from: data) { disk = d }
    }

    @discardableResult
    public func save() -> Bool {
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let enc = JSONEncoder()
            enc.dateEncodingStrategy = .iso8601
            enc.outputFormatting = [.prettyPrinted, .sortedKeys]
            try enc.encode(disk).write(to: file, options: .atomic)
            return true
        } catch {
            NSLog("Gözcü: durum kaydedilemedi: \(error.localizedDescription)")
            return false
        }
    }

    public func isAcknowledged(_ key: String) -> Bool { disk.acknowledged.contains(key) }

    public func acknowledge(_ keys: [String]) {
        let set = Set(disk.acknowledged).union(keys)
        disk.acknowledged = set.sorted()
        save()
    }

    /// İlk taramada var olan her şey "bilinen" sayılır; sonradan beliren YENİ işaretlenir.
    public func establishBaseline(_ keys: [String]) {
        guard !disk.baselineDone else { return }
        disk.baselineDone = true
        acknowledge(keys)
    }

    public func addRemoved(_ r: RemovedRecord) {
        disk.removed.insert(r, at: 0)
        save()
    }

    public func dropRemoved(id: String) {
        disk.removed.removeAll { $0.id == id }
        save()
    }
}
