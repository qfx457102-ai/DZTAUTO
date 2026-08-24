import CoreImage
import CoreMedia
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// Produces a tiny JPEG at a very low cadence for matrix-card previews. Work is serialized and the
/// cache contains only the latest JPEG, so preview demand cannot create an unbounded frame queue.
final class ThumbnailCache: @unchecked Sendable {
    private let queue = DispatchQueue(label: "wda.video.thumbnail", qos: .utility)
    private let lock = NSLock()
    private let context = CIContext(options: [.cacheIntermediates: false])
    private let maxWidth: CGFloat
    private let maxHeight: CGFloat
    private let minInterval: CMTime
    private var lastPTS = CMTime.invalid
    private var latest: Data?
    private var busy = false
    private var demandUntil = Date.distantPast

    init(maxWidth: Int = 240, maxHeight: Int = 426, maxFPS: Int = 1) {
        self.maxWidth = CGFloat(maxWidth)
        self.maxHeight = CGFloat(maxHeight)
        self.minInterval = CMTime(value: 1, timescale: CMTimeScale(max(1, maxFPS)))
    }

    func requestDemand(for duration: TimeInterval = 3.0) {
        lock.lock(); demandUntil = max(demandUntil, Date().addingTimeInterval(duration)); lock.unlock()
    }

    func consume(_ sampleBuffer: CMSampleBuffer) {
        guard let pixelBuffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        lock.lock()
        guard Date() <= demandUntil else { lock.unlock(); return }
        if busy { lock.unlock(); return }
        if lastPTS.isValid {
            let delta = CMTimeSubtract(pts, lastPTS)
            if delta.isValid && CMTimeCompare(delta, minInterval) < 0 { lock.unlock(); return }
        }
        busy = true
        lastPTS = pts
        lock.unlock()

        let retained = pixelBuffer
        queue.async { [weak self] in
            guard let self else { return }
            defer { self.lock.lock(); self.busy = false; self.lock.unlock() }
            autoreleasepool {
                guard let jpeg = self.makeJPEG(retained) else { return }
                self.lock.lock(); self.latest = jpeg; self.lock.unlock()
            }
        }
    }

    func snapshot() -> Data? {
        lock.lock(); defer { lock.unlock() }
        return latest
    }

    private func makeJPEG(_ pixelBuffer: CVPixelBuffer) -> Data? {
        let input = CIImage(cvPixelBuffer: pixelBuffer)
        let extent = input.extent
        guard extent.width > 0, extent.height > 0 else { return nil }
        let scale = min(1.0, min(maxWidth / extent.width, maxHeight / extent.height))
        let scaled = input.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
        guard let cgImage = context.createCGImage(scaled, from: scaled.extent) else { return nil }
        let output = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(output, UTType.jpeg.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(destination, cgImage, [kCGImageDestinationLossyCompressionQuality: 0.55] as CFDictionary)
        guard CGImageDestinationFinalize(destination) else { return nil }
        return output as Data
    }
}
