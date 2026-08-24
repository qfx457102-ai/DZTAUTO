import CoreMedia
import Foundation

final class VideoPipeline: @unchecked Sendable {
    enum PipelineError: Error { case alreadyRunning }

    private let configuration: VideoConfiguration
    private let server: TCPVideoServer
    private let frameGate: FrameGate
    private let thumbnailCache = ThumbnailCache()
    private lazy var thumbnailServer = ThumbnailServer(
        port: configuration.thumbnailPort,
        onDemand: { [weak self] in self?.thumbnailCache.requestDemand() },
        snapshot: { [weak self] in self?.thumbnailCache.snapshot() }
    )
    private let stateLock = NSLock()
    private var running = false
    private var paused = false
    private var profile: VideoProfile
    private lazy var encoder = H264Encoder(profile: profile) { [weak self] result in
        switch result {
        case .success(let accessUnit): self?.server.send(accessUnit)
        case .failure: break
        }
    }
    private lazy var controlServer = VideoControlServer(
        port: configuration.controlPort,
        currentMode: { [weak self] in self?.currentMode ?? .off },
        onMode: { [weak self] mode in self?.setMode(mode) }
    )

    var currentMode: VideoMode {
        stateLock.lock(); defer { stateLock.unlock() }
        return profile.mode
    }

    init(configuration: VideoConfiguration) {
        self.configuration = configuration
        self.profile = configuration.initialProfile
        self.server = TCPVideoServer(configuration: configuration)
        self.frameGate = FrameGate(maxFPS: configuration.initialProfile.maxFPS,
                                   maxInFlight: configuration.initialProfile.maxInFlightFrames)
        self.server.onClientConnected = { [weak self] in self?.encoder.requestKeyframe() }
        self.server.onResyncRequested = { [weak self] in self?.encoder.requestKeyframe() }
    }

    func start() throws {
        stateLock.lock()
        guard !running else { stateLock.unlock(); throw PipelineError.alreadyRunning }
        stateLock.unlock()
        do {
            try server.start()
            try controlServer.start()
            try thumbnailServer.start()
            stateLock.lock(); running = true; paused = false; stateLock.unlock()
        } catch {
            server.stop(); controlServer.stop(); thumbnailServer.stop(); throw error
        }
    }

    func stop() {
        stateLock.lock(); running = false; paused = false; stateLock.unlock()
        frameGate.reset(); encoder.invalidate(); thumbnailServer.stop(); controlServer.stop(); server.stop()
    }

    func setPaused(_ paused: Bool) {
        stateLock.lock(); self.paused = paused; stateLock.unlock()
    }

    func setMode(_ mode: VideoMode) {
        let next = VideoProfile.profile(for: mode)
        stateLock.lock()
        let changed = profile != next
        profile = next
        stateLock.unlock()
        guard changed else { return }
        frameGate.update(maxFPS: next.maxFPS, maxInFlight: next.maxInFlightFrames)
        encoder.updateProfile(next)
        server.updateProfile(next)
    }

    func consume(_ sampleBuffer: CMSampleBuffer) {
        // Card previews are generated at ~1 fps even when continuous H.264 is Off. This keeps matrix
        // bandwidth tiny while still giving the operator a current visual.
        thumbnailCache.consume(sampleBuffer)
        stateLock.lock()
        let snapshot = profile
        let shouldProcess = running && !paused && snapshot.mode != .off
        stateLock.unlock()
        guard shouldProcess, server.hasClient else { return }
        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        guard frameGate.tryAcquire(pts: pts) else { return }
        encoder.encode(sampleBuffer) { [weak self] in self?.frameGate.release() }
    }
}
