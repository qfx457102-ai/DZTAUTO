import Foundation
import Network

/// Low-latency, single-consumer H.264 TCP server.
///
/// Production invariants:
/// - exactly one NWConnection send is in flight per client;
/// - stale P frames are never allowed to build a latency queue;
/// - if an access unit must be dropped, the stream enters resync mode and discards
///   non-keyframes until the encoder produces a fresh IDR (with SPS/PPS);
/// - a slow consumer therefore causes a brief visual discontinuity, not seconds of stale video.
final class TCPVideoServer: @unchecked Sendable {
    enum ServerError: Error {
        case invalidPort
    }

    private let configuration: VideoConfiguration
    private var maxPendingNetworkBytes: Int
    private let queue = DispatchQueue(label: "wda.video.tcp", qos: .userInteractive)
    private var listener: NWListener?
    private var client: ClientState?
    private let connectionStateLock = NSLock()
    private var clientConnected = false

    var onClientConnected: (@Sendable () -> Void)?
    var onResyncRequested: (@Sendable () -> Void)?

    var hasClient: Bool {
        connectionStateLock.lock()
        defer { connectionStateLock.unlock() }
        return clientConnected
    }

    init(configuration: VideoConfiguration) {
        self.configuration = configuration
        self.maxPendingNetworkBytes = configuration.initialProfile.maxPendingNetworkBytes
    }

    func updateProfile(_ profile: VideoProfile) {
        queue.async { [weak self] in
            guard let self else { return }
            self.maxPendingNetworkBytes = profile.maxPendingNetworkBytes
            if let client = self.client {
                client.pending = nil
                client.needsResync = true
            }
            self.onResyncRequested?()
        }
    }

    func start() throws {
        guard let port = NWEndpoint.Port(rawValue: configuration.port) else { throw ServerError.invalidPort }
        let tcp = NWProtocolTCP.Options()
        tcp.noDelay = true
        let parameters = NWParameters(tls: nil, tcp: tcp)
        parameters.allowLocalEndpointReuse = true
        let listener = try NWListener(using: parameters, on: port)
        listener.newConnectionHandler = { [weak self] connection in
            self?.accept(connection)
        }
        listener.stateUpdateHandler = { _ in }
        self.listener = listener
        listener.start(queue: queue)
    }

    func stop() {
        queue.async { [weak self] in
            self?.client?.connection.cancel()
            self?.client = nil
            self?.setClientConnected(false)
            self?.listener?.cancel()
            self?.listener = nil
        }
    }

    func send(_ accessUnit: H264AccessUnit) {
        queue.async { [weak self] in
            guard let self, let client = self.client else { return }

            if client.needsResync {
                guard accessUnit.isKeyframe else { return }
                client.needsResync = false
                client.pending = accessUnit
                self.pump(client)
                return
            }

            if client.inFlight {
                // Keep at most one waiting AU. Replacing an unsent P frame with another P frame would
                // break the reference chain, so move to a deterministic IDR resync instead.
                if client.pending == nil {
                    client.pending = accessUnit
                    return
                }

                client.pending = nil
                client.needsResync = true
                self.onResyncRequested?()
                return
            }

            client.pending = accessUnit
            self.pump(client)
        }
    }

    private func pump(_ client: ClientState) {
        guard self.client === client, !client.inFlight, let next = client.pending else { return }
        client.pending = nil

        // A single access unit can occasionally be large on scene changes. Do not let a pathological
        // frame consume ReplayKit's constrained extension memory indefinitely.
        if next.data.count > maxPendingNetworkBytes {
            client.needsResync = true
            onResyncRequested?()
            return
        }

        client.inFlight = true
        client.connection.send(content: next.data, completion: .contentProcessed { [weak self, weak client] error in
            guard let self, let client else { return }
            self.queue.async {
                guard self.client === client else { return }
                client.inFlight = false

                if error != nil {
                    client.connection.cancel()
                    self.client = nil
                    self.setClientConnected(false)
                    return
                }

                if client.needsResync {
                    // Drop anything waiting from the old prediction chain. The encoder callback will
                    // eventually supply a new IDR, which send(_:) is allowed to pass through.
                    client.pending = nil
                }
                self.pump(client)
            }
        })
    }

    private func accept(_ connection: NWConnection) {
        queue.async { [weak self] in
            guard let self else { return }
            // Single consumer by design: deterministic latency and bounded memory for production device farms.
            self.client?.connection.cancel()
            let state = ClientState(connection: connection)
            self.client = state
            self.setClientConnected(false)

            connection.stateUpdateHandler = { [weak self, weak state] newState in
                guard let self, let state else { return }
                switch newState {
                case .ready:
                    self.setClientConnected(true)
                    self.onClientConnected?()
                case .failed, .cancelled:
                    self.queue.async {
                        if self.client === state {
                            self.client = nil
                            self.setClientConnected(false)
                        }
                    }
                default:
                    break
                }
            }
            connection.start(queue: self.queue)
        }
    }

    private func setClientConnected(_ connected: Bool) {
        connectionStateLock.lock()
        clientConnected = connected
        connectionStateLock.unlock()
    }
}

private final class ClientState: @unchecked Sendable {
    let connection: NWConnection
    var inFlight = false
    var pending: H264AccessUnit?
    var needsResync = false

    init(connection: NWConnection) {
        self.connection = connection
    }
}
