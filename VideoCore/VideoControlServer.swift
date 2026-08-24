import Foundation
import Network

/// Small line-delimited JSON control plane kept separate from the raw Annex-B video socket.
/// Commands are intentionally tiny and idempotent: {"mode":"focus"}\n
final class VideoControlServer: @unchecked Sendable {
    private let port: UInt16
    private let queue = DispatchQueue(label: "wda.video.control", qos: .userInitiated)
    private var listener: NWListener?
    private let onMode: @Sendable (VideoMode) -> Void
    private let currentMode: @Sendable () -> VideoMode

    init(port: UInt16,
         currentMode: @escaping @Sendable () -> VideoMode,
         onMode: @escaping @Sendable (VideoMode) -> Void) {
        self.port = port
        self.currentMode = currentMode
        self.onMode = onMode
    }

    func start() throws {
        guard let nwPort = NWEndpoint.Port(rawValue: port) else { throw NSError(domain: "VideoControl", code: 1) }
        let tcp = NWProtocolTCP.Options()
        tcp.noDelay = true
        let parameters = NWParameters(tls: nil, tcp: tcp)
        let listener = try NWListener(using: parameters, on: nwPort)
        listener.newConnectionHandler = { [weak self] connection in self?.accept(connection) }
        self.listener = listener
        listener.start(queue: queue)
    }

    func stop() {
        queue.async { [weak self] in self?.listener?.cancel(); self?.listener = nil }
    }

    private func accept(_ connection: NWConnection) {
        connection.start(queue: queue)
        receiveLine(connection, buffer: Data())
    }

    private func receiveLine(_ connection: NWConnection, buffer: Data) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] data, _, complete, error in
            guard let self else { return }
            if error != nil || complete { connection.cancel(); return }
            var next = buffer
            if let data { next.append(data) }
            while let newline = next.firstIndex(of: 0x0A) {
                let line = next.prefix(upTo: newline)
                next.removeSubrange(...newline)
                self.handle(Data(line), connection: connection)
            }
            if next.count > 16 * 1024 { connection.cancel(); return }
            self.receiveLine(connection, buffer: next)
        }
    }

    private func handle(_ data: Data, connection: NWConnection) {
        struct Command: Decodable { let mode: String? }
        struct Reply: Encodable { let ok: Bool; let mode: String; let error: String? }
        let reply: Reply
        do {
            let command = try JSONDecoder().decode(Command.self, from: data)
            guard let raw = command.mode, let mode = VideoMode(rawValue: raw.lowercased()) else {
                throw NSError(domain: "VideoControl", code: 2, userInfo: [NSLocalizedDescriptionKey: "invalid mode"])
            }
            onMode(mode)
            reply = Reply(ok: true, mode: mode.rawValue, error: nil)
        } catch {
            reply = Reply(ok: false, mode: currentMode().rawValue, error: error.localizedDescription)
        }
        if let encoded = try? JSONEncoder().encode(reply) {
            var payload = encoded; payload.append(0x0A)
            connection.send(content: payload, completion: .contentProcessed { _ in })
        }
    }
}
