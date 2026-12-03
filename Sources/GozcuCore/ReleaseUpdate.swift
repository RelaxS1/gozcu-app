import Foundation

/// GitHub "son sürüm" yanıtından bu platformun paketi. Mac ve Windows aynı kuralı kullanır: etiket `v2.3.0`,
/// paket adı önek + sürüm + sonek (`Gozcu-Mac-2.3.0.zip`, `Gozcu-Kurulum-2.3.0.exe`), bütünlük `digest` (sha256).
public struct ReleaseUpdate: Equatable, Sendable {
    public static let repository = "RelaxS1/gozcu-app"
    public static let latestURL = URL(string: "https://api.github.com/repos/\(repository)/releases/latest")!

    public let version: String
    public let assetName: String
    public let downloadURL: URL
    /// Küçük harf onaltılık SHA-256; GitHub vermediyse nil.
    public let sha256: String?

    public init(version: String, assetName: String, downloadURL: URL, sha256: String?) {
        self.version = version
        self.assetName = assetName
        self.downloadURL = downloadURL
        self.sha256 = sha256
    }

    public struct Published: Sendable {
        public let version: String
        public let package: ReleaseUpdate?
    }

    public static func parse(_ data: Data, assetPrefix: String, assetSuffix: String) -> ReleaseUpdate? {
        readPublished(data, assetPrefix: assetPrefix, assetSuffix: assetSuffix)?.package
    }

    /// Kararlı sürüm etiketi, bu platformun paketinden bağımsız olarak doğrulanır.
    public static func readPublished(_ data: Data, assetPrefix: String, assetSuffix: String) -> Published? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              (root["draft"] as? Bool) != true, (root["prerelease"] as? Bool) != true,
              let tag = root["tag_name"] as? String else { return nil }
        let version = tag.hasPrefix("v") ? String(tag.dropFirst()) : tag
        guard components(version) != nil else { return nil }
        let package = readPackage(root["assets"] as? [[String: Any]] ?? [], version: version,
                                  assetPrefix: assetPrefix, assetSuffix: assetSuffix)
        return Published(version: version, package: package)
    }

    private static func readPackage(_ assets: [[String: Any]], version: String,
                                    assetPrefix: String, assetSuffix: String) -> ReleaseUpdate? {
        let wanted = assetPrefix + version + assetSuffix
        guard let asset = assets.first(where: { ($0["name"] as? String) == wanted }),
              let link = asset["browser_download_url"] as? String, let url = URL(string: link), url.scheme == "https",
              url.host == "github.com" || url.host?.hasSuffix(".githubusercontent.com") == true else { return nil }
        var digest: String?
        if let raw = asset["digest"] as? String, raw.hasPrefix("sha256:") {
            let hex = raw.dropFirst("sha256:".count).lowercased()
            if hex.count == 64, hex.allSatisfy(\.isHexDigit) { digest = hex }
        }
        return ReleaseUpdate(version: version, assetName: wanted, downloadURL: url, sha256: digest)
    }

    /// "2.10.0" > "2.9.3"; eksik parça 0 sayılır ("2.2" == "2.2.0"). Bozuk sürüm hiçbir zaman yeni sayılmaz.
    public static func isNewer(_ candidate: String, than current: String) -> Bool {
        guard let a = components(candidate), let b = components(current) else { return false }
        for i in 0..<max(a.count, b.count) {
            let x = i < a.count ? a[i] : 0, y = i < b.count ? b[i] : 0
            if x != y { return x > y }
        }
        return false
    }

    static func components(_ version: String) -> [Int]? {
        let parts = version.split(separator: ".", omittingEmptySubsequences: false)
        guard (1...4).contains(parts.count) else { return nil }
        var numbers: [Int] = []
        for part in parts {
            guard !part.isEmpty, part.allSatisfy(\.isASCII), let n = Int(part), n >= 0 else { return nil }
            numbers.append(n)
        }
        return numbers
    }
}
