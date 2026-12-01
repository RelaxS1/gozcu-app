import Foundation

/// Plain queries launch apps. A leading space, “open ” or “find ” searches user files.
final class LauncherSearchEngine {
    private struct Application {
        let url: URL
        let title: String
        let normalizedNames: [String]
    }

    private let fileManager = FileManager.default
    private let resultLimit = 30
    private var applications: [Application] = []
    private var activeQuery: NSMetadataQuery?
    private var observers: [NSObjectProtocol] = []

    init() {
        applications = loadApplications()
    }

    static func title(for url: URL) -> String {
        let displayName = FileManager.default.displayName(atPath: url.path)
        guard url.pathExtension.caseInsensitiveCompare("app") == .orderedSame else { return displayName }
        let stripped = displayName.lowercased().hasSuffix(".app") ? String(displayName.dropLast(4)) : displayName
        // CLI hosts can force English bundle fallback even when the user's language is Turkish.
        guard let bundle = Bundle(url: url),
              let language = Bundle.preferredLocalizations(from: bundle.localizations,
                  forPreferences: Locale.preferredLanguages).first else { return stripped }
        let strings = bundle.url(forResource: "InfoPlist", withExtension: "strings", subdirectory: nil, localization: language)
        let table = bundle.url(forResource: "InfoPlist", withExtension: "loctable")
        guard let resource = strings ?? table, let data = try? Data(contentsOf: resource),
              let plist = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any] else {
            return stripped
        }
        let values = strings != nil ? plist : (plist[language] as? [String: Any] ?? [:])
        return values["CFBundleDisplayName"] as? String ?? values["CFBundleName"] as? String ?? stripped
    }

    func search(_ raw: String, onResults: @escaping ([URL]) -> Void) {
        stop()
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { onResults([]); return }

        var term = trimmed
        var searchesFiles = raw.first?.isWhitespace == true
        for command in ["open ", "find "] where trimmed.lowercased().hasPrefix(command) {
            term = String(trimmed.dropFirst(command.count)).trimmingCharacters(in: .whitespacesAndNewlines)
            searchesFiles = true
            break
        }
        guard !term.isEmpty else { onResults([]); return }

        if term.hasPrefix("/") || term.hasPrefix("~/") {
            onResults(pathResults(term))
        } else if searchesFiles {
            onResults([])
            searchFiles(term, onResults: onResults)
        } else {
            onResults(applicationResults(term))
        }
    }

    func stop() {
        let previous = activeQuery
        activeQuery = nil
        observers.forEach { NotificationCenter.default.removeObserver($0) }
        observers.removeAll()
        previous?.stop()
    }

    /// The hub and launcher share this one index rather than scanning installed apps twice.
    func installedApplications() -> [URL] {
        applications.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }.map(\.url)
    }

    func refreshApplications() { applications = loadApplications() }

    private static func normalized(_ value: String) -> String {
        value.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: Locale(identifier: "en_US_POSIX"))
    }

    private func loadApplications() -> [Application] {
        let roots = [URL(fileURLWithPath: "/Applications", isDirectory: true),
                     fileManager.homeDirectoryForCurrentUser.appendingPathComponent("Applications", isDirectory: true),
                     URL(fileURLWithPath: "/System/Applications", isDirectory: true)]
        var urls = [URL(fileURLWithPath: "/System/Library/CoreServices/Finder.app", isDirectory: true)]
        for root in roots {
            guard let entries = fileManager.enumerator(at: root,
                includingPropertiesForKeys: [.isDirectoryKey],
                options: [.skipsPackageDescendants]) else { continue }
            var visited = 0
            for case let url as URL in entries {
                visited += 1
                if visited > 20_000 { break }
                if url.lastPathComponent.hasPrefix(".") { entries.skipDescendants(); continue }
                if url.pathExtension.caseInsensitiveCompare("app") == .orderedSame {
                    urls.append(url)
                    entries.skipDescendants()
                }
            }
        }
        var seen = Set<String>()
        return urls.compactMap { url in
            let canonical = url.standardizedFileURL
            guard seen.insert(canonical.path).inserted, fileManager.fileExists(atPath: canonical.path) else { return nil }
            let title = Self.title(for: canonical)
            return Application(url: canonical, title: title,
                               normalizedNames: [title, canonical.deletingPathExtension().lastPathComponent].map(Self.normalized))
        }
    }

    private func applicationResults(_ term: String) -> [URL] {
        let normalized = Self.normalized(term)
        let words = normalized.split(whereSeparator: \.isWhitespace).map(String.init)
        let matches = applications.compactMap { app -> (Application, Int)? in
            let ranks = app.normalizedNames.compactMap { name -> Int? in
                guard words.allSatisfy({ name.contains($0) }) else { return nil }
                if name == normalized { return 0 }
                if name.hasPrefix(normalized) { return 1 }
                return 2
            }
            guard let rank = ranks.min() else { return nil }
            return (app, rank)
        }
        return matches.sorted { left, right in
            if left.1 != right.1 { return left.1 < right.1 }
            let comparison = left.0.title.localizedStandardCompare(right.0.title)
            return comparison == .orderedSame ? left.0.url.path < right.0.url.path : comparison == .orderedAscending
        }.prefix(resultLimit).map { $0.0.url }
    }

    private func searchFiles(_ term: String, onResults: @escaping ([URL]) -> Void) {
        let query = NSMetadataQuery()
        query.searchScopes = [NSMetadataQueryUserHomeScope]
        let words = term.split(whereSeparator: \.isWhitespace).map(String.init)
        query.predicate = NSCompoundPredicate(andPredicateWithSubpredicates: words.map {
            NSPredicate(format: "%K CONTAINS[cd] %@", NSMetadataItemFSNameKey, $0)
        })
        query.notificationBatchingInterval = 0.15
        activeQuery = query
        for name in [NSNotification.Name.NSMetadataQueryDidFinishGathering, .NSMetadataQueryDidUpdate] {
            let observer = NotificationCenter.default.addObserver(forName: name, object: query, queue: .main) { [weak self, weak query] _ in
                guard let self, let query, self.activeQuery === query else { return }
                query.disableUpdates()
                var urls: [URL] = []
                for index in 0..<query.resultCount {
                    guard let item = query.result(at: index) as? NSMetadataItem,
                          let path = item.value(forAttribute: NSMetadataItemPathKey) as? String else { continue }
                    let url = URL(fileURLWithPath: path)
                    if self.isVisibleUserFile(url) { urls.append(url) }
                    if urls.count >= 300 { break }
                }
                query.enableUpdates()
                guard self.activeQuery === query else { return }
                onResults(self.rankedFiles(urls, term: term))
            }
            observers.append(observer)
        }
        if !query.start() {
            stop()
            onResults([])
        }
    }

    private func pathResults(_ term: String) -> [URL] {
        let expanded = (term as NSString).expandingTildeInPath
        let url = URL(fileURLWithPath: expanded)
        let parent = expanded.hasSuffix("/") ? url : url.deletingLastPathComponent()
        let fragment = expanded.hasSuffix("/") ? "" : url.lastPathComponent
        guard let entries = try? fileManager.contentsOfDirectory(at: parent,
            includingPropertiesForKeys: [.isHiddenKey], options: []) else { return [] }
        let normalized = Self.normalized(fragment)
        let matches = entries.filter {
            isVisibleUserFile($0) && Self.normalized(Self.title(for: $0)).contains(normalized)
        }
        return rankedFiles(matches, term: fragment)
    }

    private func isVisibleUserFile(_ url: URL) -> Bool {
        let components = url.standardizedFileURL.pathComponents.dropFirst()
        for (index, component) in components.enumerated() {
            let name = component.lowercased()
            if name.hasPrefix(".") || ["library", "cache", "caches"].contains(name) { return false }
            if index < components.count - 1 && name.hasSuffix(".app") { return false }
        }
        if url.pathExtension.caseInsensitiveCompare("app") == .orderedSame { return true }
        return (try? url.resourceValues(forKeys: [.isHiddenKey]).isHidden) != true
    }

    private func rankedFiles(_ urls: [URL], term: String) -> [URL] {
        let normalized = Self.normalized(term)
        var seen = Set<String>()
        let unique = urls.filter { seen.insert($0.standardizedFileURL.path).inserted }
        func rank(_ url: URL) -> Int {
            let name = Self.normalized(Self.title(for: url))
            if name == normalized { return 0 }
            if name.hasPrefix(normalized) { return 1 }
            return 2
        }
        return Array(unique.sorted { left, right in
            let leftRank = rank(left), rightRank = rank(right)
            if leftRank != rightRank { return leftRank < rightRank }
            let comparison = Self.title(for: left).localizedStandardCompare(Self.title(for: right))
            return comparison == .orderedSame ? left.path < right.path : comparison == .orderedAscending
        }.prefix(resultLimit))
    }

    deinit {
        activeQuery?.stop()
        observers.forEach { NotificationCenter.default.removeObserver($0) }
    }
}
