import CoreMedia
import Foundation

final class FrameGate: @unchecked Sendable {
    private let lock = NSLock()
    private var minimumFrameDuration: CMTime
    private var maxInFlight: Int
    private var lastAcceptedPTS = CMTime.invalid
    private var inFlight = 0

    init(maxFPS: Int, maxInFlight: Int) {
        self.minimumFrameDuration = CMTime(value: 1, timescale: CMTimeScale(max(1, maxFPS)))
        self.maxInFlight = max(1, maxInFlight)
    }

    func update(maxFPS: Int, maxInFlight: Int) {
        lock.lock()
        minimumFrameDuration = CMTime(value: 1, timescale: CMTimeScale(max(1, maxFPS)))
        self.maxInFlight = max(1, maxInFlight)
        lastAcceptedPTS = .invalid
        lock.unlock()
    }

    func tryAcquire(pts: CMTime) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        guard inFlight < maxInFlight else { return false }
        if lastAcceptedPTS.isValid {
            let delta = CMTimeSubtract(pts, lastAcceptedPTS)
            if delta.isValid && CMTimeCompare(delta, minimumFrameDuration) < 0 { return false }
        }
        inFlight += 1
        lastAcceptedPTS = pts
        return true
    }

    func release() {
        lock.lock(); inFlight = max(0, inFlight - 1); lock.unlock()
    }

    func reset() {
        lock.lock(); lastAcceptedPTS = .invalid; inFlight = 0; lock.unlock()
    }
}
