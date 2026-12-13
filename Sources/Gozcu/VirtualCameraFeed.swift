import Foundation
import Network

/// SplitCam Browser Source için yerel oynatıcı. Seçim değişince aynı kamera kaynağı yeni dosyayı açar.
final class VirtualCameraFeed: @unchecked Sendable {
    private let queue = DispatchQueue(label: "gozcu.sanal-kamera.http")
    private let token: String
    private var listener: NWListener?
    private var video: URL?
    private var revision = UUID().uuidString
    private var lastPoll = Date.distantPast

    init(token: String) { self.token = token }

    var url: URL { URL(string: "http://127.0.0.1:48173/\(token)/")! }

    func start(onError: @escaping @Sendable (String) -> Void) {
        queue.async {
            guard self.listener == nil else { return }
            do {
                let parameters = NWParameters.tcp
                parameters.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: 48173)
                let listener = try NWListener(using: parameters)
                listener.stateUpdateHandler = { [weak self] state in
                    if case .failed(let error) = state {
                        self?.listener?.cancel()
                        self?.listener = nil
                        onError(error.localizedDescription)
                    }
                }
                listener.newConnectionHandler = { [weak self] connection in
                    guard let self else { connection.cancel(); return }
                    connection.start(queue: self.queue)
                    self.receive(connection, buffer: Data())
                }
                self.listener = listener
                listener.start(queue: self.queue)
            } catch { onError(error.localizedDescription) }
        }
    }

    func stop() {
        queue.async {
            self.listener?.cancel()
            self.listener = nil
            self.setVideo(nil)
        }
    }

    func setVideo(_ video: URL?) {
        queue.async {
            self.video = video
            self.revision = UUID().uuidString
        }
    }

    func connected(_ callback: @escaping @Sendable (Bool) -> Void) {
        queue.async { callback(Date().timeIntervalSince(self.lastPoll) < 4) }
    }

    private func receive(_ connection: NWConnection, buffer: Data) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 8192) { [weak self] data, _, end, error in
            guard let self, let data, error == nil, buffer.count + data.count <= 16384 else {
                connection.cancel()
                return
            }
            let request = buffer + data
            if let raw = String(data: request, encoding: .utf8), raw.contains("\r\n\r\n") {
                self.respond(connection, request: raw)
            } else if end {
                connection.cancel()
            } else {
                self.receive(connection, buffer: request)
            }
        }
    }

    private func respond(_ connection: NWConnection, request: String) {
        let lines = request.components(separatedBy: "\r\n")
        let line = lines[0].split(separator: " ")
        guard line.count >= 2, line[0] == "GET" || line[0] == "HEAD" else { connection.cancel(); return }
        let head = line[0] == "HEAD"
        let root = "/\(token)/"
        switch String(line[1]) {
        case root:
            send(connection, type: "text/html; charset=utf-8", data: Data(VideoProfile.preset.player.utf8), head: head)
        case root + "state":
            lastPoll = Date()
            send(connection, type: "text/plain", data: Data((video == nil ? "" : revision).utf8), head: head)
        case root + "video?v=\(revision)":
            let range = lines.first { $0.lowercased().hasPrefix("range: bytes=") }
            sendVideo(connection, range: range, head: head)
        default:
            send(connection, type: "text/plain", data: Data(), head: head, status: "404 Not Found")
        }
    }

    private func send(_ connection: NWConnection, type: String, data: Data, head: Bool, status: String = "200 OK") {
        let header = headers(status: status, type: type, count: UInt64(data.count))
        connection.send(content: head ? header : header + data, completion: .contentProcessed { _ in connection.cancel() })
    }

    private func headers(status: String, type: String, count: UInt64, extra: String = "") -> Data {
        Data("HTTP/1.1 \(status)\r\nContent-Type: \(type)\r\nContent-Length: \(count)\r\nCache-Control: no-store\r\nConnection: close\r\n\(extra)\r\n".utf8)
    }

    private func sendVideo(_ connection: NWConnection, range: String?, head: Bool) {
        guard let video, let file = try? FileHandle(forReadingFrom: video),
              let size = try? file.seekToEnd(), size > 0 else {
            send(connection, type: "text/plain", data: Data(), head: head, status: "404 Not Found")
            return
        }
        let mimeType = video.pathExtension.lowercased() == "webm" ? "video/webm" : "video/mp4"
        var start: UInt64 = 0
        var stop = size - 1
        if let range {
            let parts = range.dropFirst("range: bytes=".count).split(separator: "-", omittingEmptySubsequences: false)
            if parts.count == 2 {
                if let offset = UInt64(parts[0]) {
                    start = offset
                    if let end = UInt64(parts[1]) { stop = min(end, stop) }
                } else if let suffix = UInt64(parts[1]), suffix > 0 {
                    start = size - min(suffix, size)
                }
            }
        }
        guard start <= stop, (try? file.seek(toOffset: start)) != nil else {
            try? file.close()
            connection.send(content: headers(status: "416 Range Not Satisfiable", type: mimeType, count: 0,
                                             extra: "Content-Range: bytes */\(size)\r\n"),
                            completion: .contentProcessed { _ in connection.cancel() })
            return
        }
        let count = stop - start + 1
        let extra = "Accept-Ranges: bytes\r\n" + (range == nil ? "" : "Content-Range: bytes \(start)-\(stop)/\(size)\r\n")
        connection.send(content: headers(status: range == nil ? "200 OK" : "206 Partial Content",
                                         type: mimeType, count: count, extra: extra),
                        completion: .contentProcessed { [weak self] error in
            if error == nil, !head, let self {
                self.sendChunk(connection, file: file, remaining: count)
            } else {
                try? file.close()
                connection.cancel()
            }
        })
    }

    private func sendChunk(_ connection: NWConnection, file: FileHandle, remaining: UInt64) {
        guard remaining > 0, let data = try? file.read(upToCount: Int(min(remaining, 65536))), !data.isEmpty else {
            try? file.close()
            connection.cancel()
            return
        }
        connection.send(content: data, completion: .contentProcessed { [weak self] error in
            if error == nil, let self {
                self.sendChunk(connection, file: file, remaining: remaining - UInt64(data.count))
            } else {
                try? file.close()
                connection.cancel()
            }
        })
    }
}
