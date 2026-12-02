import Foundation

/// Payda'ya nereden bağlanılacağı: canlı Firebase ya da yerel emülatör (test).
enum PaydaEnvironment: String, CaseIterable, Identifiable, Codable {
    case live, emulator

    var id: String { rawValue }
    var title: String { self == .live ? "Canlı Payda" : "Yerel test (emülatör)" }

    /// Canlı proje ve emülatör projesi farklıdır (emülatör `demo-payda` ile çalışır; üretime bağlanamaz).
    var projectID: String { self == .live ? "payda-platform" : "demo-payda" }
    static let region = "europe-west1"
    /// Payda web istemcisindeki herkese açık Firebase web anahtarı (`public/index.html`).
    static let apiKey = "AIzaSyD-Ci0xZRa7FBMjXM7B05OvFDWM0Eiry5Y"

    private var authBase: String {
        self == .live ? "https://identitytoolkit.googleapis.com/v1" : "http://127.0.0.1:9099/identitytoolkit.googleapis.com/v1"
    }
    private var tokenBase: String {
        self == .live ? "https://securetoken.googleapis.com/v1" : "http://127.0.0.1:9099/securetoken.googleapis.com/v1"
    }
    private var firestoreBase: String {
        (self == .live ? "https://firestore.googleapis.com/v1" : "http://127.0.0.1:8080/v1")
            + "/projects/\(projectID)/databases/(default)/documents"
    }

    var signInURL: URL { URL(string: "\(authBase)/accounts:signInWithPassword?key=\(Self.apiKey)")! }
    var refreshURL: URL { URL(string: "\(tokenBase)/token?key=\(Self.apiKey)")! }
    var runQueryURL: URL { URL(string: firestoreBase + ":runQuery")! }

    /// Alt koleksiyon sorgusu: `projects/{pid}:runQuery` (from: customers / reminders).
    func runQueryURL(parent: String) -> URL { URL(string: firestoreBase + "/" + Self.encode(parent) + ":runQuery")! }

    func documentURL(_ path: String) -> URL { URL(string: firestoreBase + "/" + Self.encode(path))! }

    private static func encode(_ path: String) -> String {
        path.split(separator: "/").map {
            String($0).addingPercentEncoding(withAllowedCharacters: .urlPathAllowed.subtracting(CharacterSet(charactersIn: "+"))) ?? String($0)
        }.joined(separator: "/")
    }

    func callableURL(_ name: String) -> URL {
        self == .live
            ? URL(string: "https://\(Self.region)-\(projectID).cloudfunctions.net/\(name)")!
            : URL(string: "http://127.0.0.1:5001/\(projectID)/\(Self.region)/\(name)")!
    }
}
