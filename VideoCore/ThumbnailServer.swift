import Foundation
import Network

/// One-shot thumbnail server. Wire format: uint32 big-endian JPEG byte length followed by JPEG bytes.
/// A zero length means no thumbnail has been produced yet. Connections close after one response.
final class ThumbnailServer: @unchecked Sendable {
    private let port: UInt16
    private let queue = DispatchQueue(label: "wda.video.thumbnail.server", qos: .utility)
    private let snapshot: @Sendable () -> Data?
    private let onDemand: @Sendable () -> Void
    private var listener: NWListener?

    init(port: UInt16, onDemand: @escaping @Sendable () -> Void, snapshot: @escaping @Sendable () -> Data?) {
        self.port = port
        self.onDemand = onDemand
        self.snapshot = snapshot
    }

    func start() throws {
        guard let nwPort = NWEndpoint.Port(rawValue: port) else { throw NSError(domain: "ThumbnailServer", code: 1) }
        let tcp = NWProtocolTCP.Options(); tcp.noDelay = true
        let parameters = NWParameters(tls: nil, tcp: tcp)
        parameters.allowLocalEndpointReuse = true
        let listener = try NWListener(using: parameters, on: nwPort)
        listener.newConnectionHandler = { [weak self] connection in self?.accept(connection) }
        self.listener = listener
        listener.start(queue: queue)
    }

    func stop() { queue.async { [weak self] in self?.listener?.cancel(); self?.listener = nil } }

    private func accept(_ connection: NWConnection) {
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            guard let self, let connection, case .ready = state else { return }
            self.onDemand()
            let jpeg = self.snapshot() ?? Data()
            var length = UInt32(jpeg.count).bigEndian
            var payload = Data(bytes: &length, count: MemoryLayout<UInt32>.size)
            payload.append(jpeg)
            connection.send(content: payload, isComplete: true, completion: .contentProcessed { _ in connection.cancel() })
        }
        connection.start(queue: queue)
    }
}
