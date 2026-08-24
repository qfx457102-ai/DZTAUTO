import CoreVideo
import Foundation
import VideoToolbox

/// Reuses a CVPixelBufferPool and VTPixelTransferSession for profile downscaling.
/// This avoids allocating a full destination buffer graph for every ReplayKit frame.
final class PixelBufferScaler {
    enum ScaleError: Error { case createTransfer(OSStatus); case createPool(CVReturn); case createBuffer(CVReturn); case transfer(OSStatus) }

    private var transferSession: VTPixelTransferSession?
    private var pool: CVPixelBufferPool?
    private var poolKey: (Int32, Int32, OSType)?

    func scaleIfNeeded(_ source: CVPixelBuffer, width: Int32, height: Int32) throws -> CVPixelBuffer {
        let sourceWidth = Int32(CVPixelBufferGetWidth(source))
        let sourceHeight = Int32(CVPixelBufferGetHeight(source))
        guard sourceWidth != width || sourceHeight != height else { return source }

        let format = CVPixelBufferGetPixelFormatType(source)
        try ensurePool(width: width, height: height, format: format)
        try ensureTransferSession()
        guard let pool, let transferSession else { throw ScaleError.createBuffer(kCVReturnError) }

        var destination: CVPixelBuffer?
        let create = CVPixelBufferPoolCreatePixelBuffer(kCFAllocatorDefault, pool, &destination)
        guard create == kCVReturnSuccess, let destination else { throw ScaleError.createBuffer(create) }
        let status = VTPixelTransferSessionTransferImage(transferSession, from: source, to: destination)
        guard status == noErr else { throw ScaleError.transfer(status) }
        return destination
    }

    func reset() {
        pool = nil
        poolKey = nil
        if let transferSession { VTPixelTransferSessionInvalidate(transferSession) }
        transferSession = nil
    }

    private func ensureTransferSession() throws {
        if transferSession != nil { return }
        var created: VTPixelTransferSession?
        let status = VTPixelTransferSessionCreate(allocator: kCFAllocatorDefault, pixelTransferSessionOut: &created)
        guard status == noErr, let created else { throw ScaleError.createTransfer(status) }
        transferSession = created
        // Target dimensions are already aspect-preserving; Normal avoids extra crop/letterbox work.
        VTSessionSetProperty(created, key: kVTPixelTransferPropertyKey_ScalingMode, value: kVTScalingMode_Normal)
    }

    private func ensurePool(width: Int32, height: Int32, format: OSType) throws {
        if let poolKey, poolKey.0 == width, poolKey.1 == height, poolKey.2 == format, pool != nil { return }
        pool = nil
        let attrs: [CFString: Any] = [
            kCVPixelBufferWidthKey: Int(width),
            kCVPixelBufferHeightKey: Int(height),
            kCVPixelBufferPixelFormatTypeKey: format,
            kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary,
            kCVPixelBufferMetalCompatibilityKey: true
        ]
        var created: CVPixelBufferPool?
        let result = CVPixelBufferPoolCreate(kCFAllocatorDefault, nil, attrs as CFDictionary, &created)
        guard result == kCVReturnSuccess, let created else { throw ScaleError.createPool(result) }
        pool = created
        poolKey = (width, height, format)
    }
}
