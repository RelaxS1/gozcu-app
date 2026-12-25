import Foundation
import GozcuCore

enum PaydaError: LocalizedError {
    case notSignedIn
    case server(String)
    case transport(String)
    /// Callable bu Payda sürümünde yok (ör. ses üretme henüz yayınlanmadı).
    case missingEndpoint(String)

    var errorDescription: String? {
        switch self {
        case .notSignedIn: return "Payda’ya giriş yapılmadı."
        case .server(let message): return message
        case .transport(let message): return "Payda’ya ulaşılamadı: \(message)"
        case .missingEndpoint(let name): return "Bu Payda sürümünde “\(name)” yok (Payda güncellenince açılır)."
        }
    }
}

/// Payda'nın REST uçlarıyla konuşan istemci. İstemci Firestore'a YAZMAZ (Payda kuralı): yazmalar
/// Payda'nın kendi yetki denetimli callable'larından (`addTxn`, `logTouch`) geçer.
actor PaydaClient {
    /// Sunucu Telegram kullanıcı adını tanıdığını bir kez söyledi.
    private var usernamesSupported = false

    struct Session: Codable {
        var uid: String
        var email: String
        var idToken: String
        var refreshToken: String
        var expiresAt: Date
    }

    let environment: PaydaEnvironment
    private var session: Session?
    private let urlSession: URLSession
    /// Uzun süren uçlar (seslendirme: sağlayıcı sesi üretene kadar bayt gelmez).
    private let slowSession: URLSession

    init(environment: PaydaEnvironment) {
        self.environment = environment
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 20
        urlSession = URLSession(configuration: configuration)
        let slow = URLSessionConfiguration.ephemeral
        slow.timeoutIntervalForRequest = 120
        slowSession = URLSession(configuration: slow)
        if let saved = PaydaKeychain.load(account: environment.rawValue),
           let data = saved.data(using: .utf8), let restored = try? JSONDecoder().decode(Session.self, from: data) {
            session = restored
        }
    }

    var signedInEmail: String? { session?.email }
    var uid: String? { session?.uid }

    // MARK: - Giriş

    func signIn(email: String, password: String) async throws {
        let json = try await post(environment.signInURL, body: ["email": email, "password": password, "returnSecureToken": true])
        guard let idToken = json["idToken"] as? String, let refresh = json["refreshToken"] as? String,
              let uid = json["localId"] as? String else { throw PaydaError.server(Self.message(json) ?? "Giriş yanıtı okunamadı.") }
        let expires = Double(json["expiresIn"] as? String ?? "3600") ?? 3600
        session = Session(uid: uid, email: json["email"] as? String ?? email, idToken: idToken, refreshToken: refresh,
                          expiresAt: Date().addingTimeInterval(expires - 120))
        persist()
    }

    func signOut() {
        session = nil
        PaydaKeychain.delete(account: environment.rawValue)
    }

    private func token() async throws -> String {
        guard var current = session else { throw PaydaError.notSignedIn }
        if Date() < current.expiresAt { return current.idToken }
        var request = URLRequest(url: environment.refreshURL)
        request.httpMethod = "POST"
        request.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        request.httpBody = Data("grant_type=refresh_token&refresh_token=\(current.refreshToken)".utf8)
        let json = try await send(request)
        guard let idToken = json["id_token"] as? String else {
            if (Self.message(json) ?? "").contains("TOKEN_EXPIRED") || (Self.message(json) ?? "").contains("INVALID_REFRESH") { signOut() }
            throw PaydaError.server(Self.message(json) ?? "Oturum yenilenemedi; yeniden giriş yap.")
        }
        current.idToken = idToken
        current.refreshToken = json["refresh_token"] as? String ?? current.refreshToken
        current.expiresAt = Date().addingTimeInterval((Double(json["expires_in"] as? String ?? "3600") ?? 3600) - 120)
        session = current
        persist()
        return idToken
    }

    private func persist() {
        guard let session, let data = try? JSONEncoder().encode(session), let text = String(data: data, encoding: .utf8) else { return }
        PaydaKeychain.save(text, account: environment.rawValue)
    }

    // MARK: - Okuma

    /// Kullanıcının üyesi olduğu projeler (Payda kuralı: `memberUids` içinde olan okur).
    func projects() async throws -> [(id: String, name: String)] {
        guard let uid = session?.uid else { throw PaydaError.notSignedIn }
        let query: [String: Any] = ["structuredQuery": [
            "from": [["collectionId": "projects"]],
            "where": ["fieldFilter": ["field": ["fieldPath": "memberUids"], "op": "ARRAY_CONTAINS",
                                      "value": ["stringValue": uid]]],
        ]]
        var request = URLRequest(url: environment.runQueryURL)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(try await token())", forHTTPHeaderField: "Authorization")
        request.httpBody = try JSONSerialization.data(withJSONObject: query)
        let (data, response) = try await transport(request)
        guard (response as? HTTPURLResponse)?.statusCode == 200,
              let rows = try JSONSerialization.jsonObject(with: data) as? [[String: Any]] else {
            throw PaydaError.server(Self.message((try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:])
                                    ?? "Projeler okunamadı.")
        }
        return rows.compactMap { row in
            guard let document = row["document"] as? [String: Any], let name = document["name"] as? String else { return nil }
            let fields = FirestoreValue.fields(document["fields"])
            return (String(name.split(separator: "/").last ?? ""), fields["name"] as? String ?? "Proje")
        }
    }

    func project(_ pid: String) async throws -> (config: PaydaProjectConfig, riskThreshold: Int) {
        let fields = try await document("projects/\(pid)") ?? [:]
        let config = PaydaProjectConfig(
            id: pid, name: fields["name"] as? String ?? "Proje",
            accounts: FirestoreValue.names(fields["accounts"]),
            banks: FirestoreValue.names(fields["banks"]),
            // Payda'nın aynası (web `work.saleCats/tones` + sunucu txn.js): alan HİÇ YOKSA Payda'nın varsayılanı,
            // alan var ama boşsa yöneticinin kararı → boş (Payda da o zaman satış almaz).
            saleCategories: fields["saleCats"] == nil ? PaydaProjectConfig.defaultSaleCategories : FirestoreValue.names(fields["saleCats"]),
            tones: fields["tones"] == nil ? PaydaProjectConfig.defaultTones : FirestoreValue.names(fields["tones"]),
            priceListTitles: FirestoreValue.names(fields["fiyatListeBasliklari"]))
        let raw = fields["musteriEngelEsik"]
        let threshold = raw == nil ? 4 : Int(FirestoreValue.number(raw))
        return (config, (0...20).contains(threshold) ? threshold : 4)
    }

    /// Müşteri kartı; numaranın farklı yazımlarını da dener. Kart yoksa nil (yeni müşteri).
    func customer(_ pid: String, phone: String) async throws -> PaydaCustomer? {
        for candidate in PaydaPhone.lookupCandidates(phone) {
            if let fields = try await document("projects/\(pid)/customers/\(candidate)") {
                return PaydaCustomer(phone: candidate, fields: fields)
            }
        }
        return nil
    }

    private func document(_ path: String) async throws -> [String: Any]? {
        var request = URLRequest(url: environment.documentURL(path))
        request.setValue("Bearer \(try await token())", forHTTPHeaderField: "Authorization")
        let (data, response) = try await transport(request)
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        if status == 404 { return nil }
        let json = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:]
        guard status == 200 else { throw PaydaError.server(Self.message(json) ?? "Payda belgesi okunamadı (\(status)).") }
        return FirestoreValue.fields(json["fields"])
    }

    /// Ortak hazır metinler (`shared/content.snippets`). Okuma izni yoksa (pay ortağı) nil.
    func snippets(_ pid: String) async throws -> [PaydaSnippet]? {
        let fields: [String: Any]
        do { fields = try await document("projects/\(pid)/shared/content") ?? [:] } catch PaydaError.server(let text)
            where text.localizedCaseInsensitiveContains("permission") { return nil }
        let groups = fields["snippets"] as? [String: Any] ?? [:]
        return groups.keys.sorted().flatMap { category in
            (groups[category] as? [Any] ?? []).compactMap { item -> PaydaSnippet? in
                guard let map = item as? [String: Any] else { return nil }
                let body = (map["body"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                guard !body.isEmpty else { return nil }
                return PaydaSnippet(category: category, title: map["title"] as? String ?? "", body: body)
            }
        }
    }

    /// `lastAt` alanı (satış VE görüşme yazar) imleçten yeni olan müşteri kartlarının kimlikleri.
    /// İmleç yoksa yalnız en yeni damga döner (başlangıç noktası).
    func changedCustomers(_ pid: String, after cursor: String?) async throws -> (ids: [String], cursor: String?) {
        var query: [String: Any] = [
            "from": [["collectionId": "customers"]],
            "select": ["fields": [["fieldPath": "lastAt"]]],
            "orderBy": [["field": ["fieldPath": "lastAt"], "direction": cursor == nil ? "DESCENDING" : "ASCENDING"]],
            "limit": cursor == nil ? 1 : 50,
        ]
        if let cursor {
            query["where"] = ["fieldFilter": ["field": ["fieldPath": "lastAt"], "op": "GREATER_THAN",
                                              "value": ["timestampValue": cursor]]]
        }
        let rows = try await runQuery(parent: "projects/\(pid)", query: query)
        let ids = rows.map { String($0.name.split(separator: "/").last ?? "") }
        let latest = rows.compactMap { $0.fields["lastAt"] as? String }.max()
        return (cursor == nil ? [] : ids, latest ?? cursor)
    }

    /// Kullanıcının KENDİ açık hatırlatmaları (Payda kuralı: çalışan yalnız `byUid == uid` okur).
    func myReminders(_ pid: String) async throws -> [PaydaReminder] {
        guard let uid = session?.uid else { throw PaydaError.notSignedIn }
        func equal(_ field: String, _ value: [String: Any]) -> [String: Any] {
            ["fieldFilter": ["field": ["fieldPath": field], "op": "EQUAL", "value": value]]
        }
        let query: [String: Any] = [
            "from": [["collectionId": "reminders"]],
            "where": ["compositeFilter": ["op": "AND", "filters": [equal("byUid", ["stringValue": uid]),
                                                                  equal("done", ["booleanValue": false])]]],
            "limit": 60,
        ]
        return try await runQuery(parent: "projects/\(pid)", query: query).map { row in
            PaydaReminder(id: String(row.name.split(separator: "/").last ?? ""), note: row.fields["note"] as? String ?? "",
                          dueAtMs: FirestoreValue.number(row.fields["dueAtMs"]), phone: row.fields["phone"] as? String ?? "",
                          account: row.fields["acc"] as? String ?? "", done: row.fields["done"] as? Bool ?? false)
        }.sorted { $0.dueAtMs < $1.dueAtMs }
    }

    private func runQuery(parent: String, query: [String: Any]) async throws -> [(name: String, fields: [String: Any])] {
        var request = URLRequest(url: environment.runQueryURL(parent: parent))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(try await token())", forHTTPHeaderField: "Authorization")
        request.httpBody = try JSONSerialization.data(withJSONObject: ["structuredQuery": query])
        let (data, response) = try await transport(request)
        let parsed = try? JSONSerialization.jsonObject(with: data)
        guard (response as? HTTPURLResponse)?.statusCode == 200, let rows = parsed as? [[String: Any]] else {
            let json = (parsed as? [[String: Any]])?.first ?? (parsed as? [String: Any]) ?? [:]
            throw PaydaError.server(Self.message(json) ?? "Payda sorgusu okunamadı (\((response as? HTTPURLResponse)?.statusCode ?? 0)).")
        }
        return rows.compactMap { row in
            guard let document = row["document"] as? [String: Any], let name = document["name"] as? String else { return nil }
            return (name, FirestoreValue.fields(document["fields"]))
        }
    }

    // MARK: - Yazma (Payda callable)

    func call(_ name: String, data: [String: Any], slow: Bool = false) async throws -> Any? {
        if TelegramSupport.carriesUsername(data) { try await requireUsernameSupport(data["pid"] as? String ?? "") }
        return try await sendCall(name, data: data, slow: slow)
    }

    /// Eski Payda "@mia99" yazısını reddetmez, "99" numarası sanıp BAŞKA müşteriye yazar. Bu yüzden kullanıcı adı taşıyan her
    /// kayıttan önce sunucuya sorulur; tanımıyorsa kayıt hiç gönderilmez. Olumsuz cevap saklanmaz (Payda her an güncellenebilir).
    private func requireUsernameSupport(_ pid: String) async throws {
        if usernamesSupported { return }
        do {
            _ = try await sendCall("logTouch", data: ["pid": pid, "phone": TelegramSupport.probe, "acc": ""])
        } catch PaydaError.server(let message) where TelegramSupport.accepted(message) {
            usernamesSupported = true
            return
        } catch PaydaError.server(let message) where TelegramSupport.refused(message) {
        }
        throw PaydaError.server(TelegramSupport.notYet)
    }

    private func sendCall(_ name: String, data: [String: Any], slow: Bool = false) async throws -> Any? {
        var request = URLRequest(url: environment.callableURL(name))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue("Bearer \(try await token())", forHTTPHeaderField: "Authorization")
        request.httpBody = try JSONSerialization.data(withJSONObject: ["data": data])
        let (body, response) = try await transport(request, session: slow ? slowSession : urlSession)
        let json = (try? JSONSerialization.jsonObject(with: body)) as? [String: Any] ?? [:]
        if let error = json["error"] as? [String: Any] {
            throw PaydaError.server(error["message"] as? String ?? "Payda işlemi reddetti.")
        }
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        if status == 404 { throw PaydaError.missingEndpoint(name) }
        guard status == 200 else {
            throw PaydaError.server("Payda işlemi tamamlanamadı (\(status)).")
        }
        return json["result"]
    }

    // MARK: - Ağ

    private func post(_ url: URL, body: [String: Any]) async throws -> [String: Any] {
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        return try await send(request)
    }

    private func send(_ request: URLRequest) async throws -> [String: Any] {
        let (data, _) = try await transport(request)
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] ?? [:]
    }

    private func transport(_ request: URLRequest, session: URLSession? = nil) async throws -> (Data, URLResponse) {
        do { return try await (session ?? urlSession).data(for: request) } catch {
            throw PaydaError.transport(error.localizedDescription)
        }
    }

    private static func message(_ json: [String: Any]) -> String? {
        if let error = json["error"] as? [String: Any] {
            let raw = error["message"] as? String ?? ""
            switch raw {
            case "INVALID_PASSWORD", "EMAIL_NOT_FOUND", "INVALID_LOGIN_CREDENTIALS": return "E-posta ya da şifre yanlış."
            case "USER_DISABLED": return "Bu Payda hesabı kapatılmış."
            case let text where text.hasPrefix("TOO_MANY_ATTEMPTS"): return "Çok fazla deneme; biraz sonra tekrar dene."
            default: return raw.isEmpty ? nil : raw
            }
        }
        return nil
    }
}
