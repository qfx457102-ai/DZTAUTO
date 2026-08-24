import CoreMedia
import Foundation
import VideoToolbox

final class H264Encoder: @unchecked Sendable {
    typealias OutputHandler = @Sendable (Result<H264AccessUnit, Error>) -> Void

    enum EncoderError: Error {
        case noImageBuffer
        case createSession(OSStatus)
        case configureSession(OSStatus)
        case encode(OSStatus)
        case malformedSample
    }

    private var profile: VideoProfile
    private let outputHandler: OutputHandler
    private let queue = DispatchQueue(label: "wda.video.encoder", qos: .userInteractive)
    private var session: VTCompressionSession?
    private var dimensions: (width: Int32, height: Int32)?
    private let scaler = PixelBufferScaler()
    private let forceKeyframeLock = NSLock()
    private var forceNextKeyframe = false

    init(profile: VideoProfile, outputHandler: @escaping OutputHandler) {
        self.profile = profile
        self.outputHandler = outputHandler
    }

    deinit {
        invalidate()
    }

    func encode(_ sampleBuffer: CMSampleBuffer, completion: @escaping @Sendable () -> Void) {
        guard let imageBuffer = CMSampleBufferGetImageBuffer(sampleBuffer) else {
            outputHandler(.failure(EncoderError.noImageBuffer))
            completion()
            return
        }

        let pts = CMSampleBufferGetPresentationTimeStamp(sampleBuffer)
        // Capturing a CVPixelBuffer in the closure retains the underlying CF object until submission completes.
        let retained = imageBuffer

        queue.async { [weak self] in
            guard let self else {
                completion()
                return
            }
            do {
                let target = self.targetDimensions(for: retained)
                let prepared = try self.scaler.scaleIfNeeded(retained, width: target.width, height: target.height)
                try self.ensureSession(for: prepared)
                guard let session = self.session else {
                    throw EncoderError.malformedSample
                }

                var flags = VTEncodeInfoFlags()
                let frameProperties: CFDictionary?
                self.forceKeyframeLock.lock()
                let shouldForceKeyframe = self.forceNextKeyframe
                self.forceNextKeyframe = false
                self.forceKeyframeLock.unlock()
                if shouldForceKeyframe {
                    frameProperties = [kVTEncodeFrameOptionKey_ForceKeyFrame as String: true] as CFDictionary
                } else {
                    frameProperties = nil
                }

                let completionBox = Unmanaged.passRetained(CompletionBox(completion))
                let status = VTCompressionSessionEncodeFrame(
                    session,
                    imageBuffer: prepared,
                    presentationTimeStamp: pts,
                    duration: .invalid,
                    frameProperties: frameProperties,
                    sourceFrameRefcon: completionBox.toOpaque(),
                    infoFlagsOut: &flags
                )
                if status != noErr {
                    completionBox.release()
                    throw EncoderError.encode(status)
                }
            } catch {
                self.outputHandler(.failure(error))
                completion()
            }
        }
    }


    func updateProfile(_ profile: VideoProfile) {
        queue.sync {
            self.profile = profile
            if let session {
                VTCompressionSessionCompleteFrames(session, untilPresentationTimeStamp: .invalid)
                VTCompressionSessionInvalidate(session)
            }
            session = nil
            dimensions = nil
            scaler.reset()
        }
        requestKeyframe()
    }

    func requestKeyframe() {
        forceKeyframeLock.lock()
        forceNextKeyframe = true
        forceKeyframeLock.unlock()
    }

    func invalidate() {
        queue.sync {
            if let session {
                VTCompressionSessionCompleteFrames(session, untilPresentationTimeStamp: .invalid)
                VTCompressionSessionInvalidate(session)
            }
            session = nil
            dimensions = nil
            scaler.reset()
        }
    }

    private func targetDimensions(for pixelBuffer: CVPixelBuffer) -> (width: Int32, height: Int32) {
        let sourceWidth = Int32(CVPixelBufferGetWidth(pixelBuffer))
        let sourceHeight = Int32(CVPixelBufferGetHeight(pixelBuffer))
        guard profile.targetShortEdge > 0 && profile.targetLongEdge > 0 else {
            return (max(2, sourceWidth & ~1), max(2, sourceHeight & ~1))
        }
        let boundWidth = sourceWidth <= sourceHeight ? profile.targetShortEdge : profile.targetLongEdge
        let boundHeight = sourceWidth <= sourceHeight ? profile.targetLongEdge : profile.targetShortEdge
        let scale = min(1.0, min(Double(boundWidth) / Double(sourceWidth), Double(boundHeight) / Double(sourceHeight)))
        return (max(2, Int32(Double(sourceWidth) * scale) & ~1),
                max(2, Int32(Double(sourceHeight) * scale) & ~1))
    }

    private func ensureSession(for pixelBuffer: CVPixelBuffer) throws {
        let width = Int32(CVPixelBufferGetWidth(pixelBuffer))
        let height = Int32(CVPixelBufferGetHeight(pixelBuffer))
        if let dimensions, dimensions.width == width, dimensions.height == height, session != nil {
            return
        }

        if let session {
            VTCompressionSessionCompleteFrames(session, untilPresentationTimeStamp: .invalid)
            VTCompressionSessionInvalidate(session)
            self.session = nil
        }

        var created: VTCompressionSession?
        let status = VTCompressionSessionCreate(
            allocator: kCFAllocatorDefault,
            width: width,
            height: height,
            codecType: kCMVideoCodecType_H264,
            encoderSpecification: [kVTVideoEncoderSpecification_EnableHardwareAcceleratedVideoEncoder as String: true] as CFDictionary,
            imageBufferAttributes: nil,
            compressedDataAllocator: nil,
            outputCallback: Self.outputCallback,
            refcon: Unmanaged.passUnretained(self).toOpaque(),
            compressionSessionOut: &created
        )
        guard status == noErr, let created else { throw EncoderError.createSession(status) }
        session = created
        dimensions = (width, height)

        try set(created, kVTCompressionPropertyKey_RealTime, kCFBooleanTrue)
        try set(created, kVTCompressionPropertyKey_AllowFrameReordering, kCFBooleanFalse)
        try set(created, kVTCompressionPropertyKey_ProfileLevel, kVTProfileLevel_H264_Main_AutoLevel)
        try set(created, kVTCompressionPropertyKey_AverageBitRate, profile.bitrate as CFNumber)
        try set(created, kVTCompressionPropertyKey_ExpectedFrameRate, profile.maxFPS as CFNumber)
        try set(created, kVTCompressionPropertyKey_MaxKeyFrameInterval, (profile.maxFPS * profile.keyframeIntervalSeconds) as CFNumber)
        try set(created, kVTCompressionPropertyKey_MaxKeyFrameIntervalDuration, profile.keyframeIntervalSeconds as CFNumber)
        let dataRateLimits: [NSNumber] = [NSNumber(value: profile.bitrate / 8), 1]
        try set(created, kVTCompressionPropertyKey_DataRateLimits, dataRateLimits as CFArray)

        let prepareStatus = VTCompressionSessionPrepareToEncodeFrames(created)
        guard prepareStatus == noErr else { throw EncoderError.configureSession(prepareStatus) }
    }

    private func set(_ session: VTCompressionSession, _ key: CFString, _ value: CFTypeRef) throws {
        let status = VTSessionSetProperty(session, key: key, value: value)
        guard status == noErr else { throw EncoderError.configureSession(status) }
    }

    private static let outputCallback: VTCompressionOutputCallback = { refcon, sourceFrameRefcon, status, infoFlags, sampleBuffer in
        let completion: (() -> Void)?
        if let sourceFrameRefcon {
            completion = Unmanaged<CompletionBox>.fromOpaque(sourceFrameRefcon).takeRetainedValue().completion
        } else {
            completion = nil
        }
        defer { completion?() }

        guard let refcon else { return }
        let encoder = Unmanaged<H264Encoder>.fromOpaque(refcon).takeUnretainedValue()
        guard status == noErr, !infoFlags.contains(.frameDropped), let sampleBuffer else {
            encoder.outputHandler(.failure(EncoderError.encode(status)))
            return
        }

        do {
            encoder.outputHandler(.success(try Self.makeAnnexBAccessUnit(from: sampleBuffer)))
        } catch {
            encoder.outputHandler(.failure(error))
        }
    }

    private static func makeAnnexBAccessUnit(from sampleBuffer: CMSampleBuffer) throws -> H264AccessUnit {
        guard let attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, createIfNecessary: false) as? [[CFString: Any]],
              let first = attachments.first else {
            throw EncoderError.malformedSample
        }
        let isKeyframe = !(first[kCMSampleAttachmentKey_NotSync] as? Bool ?? false)
        var output = Data()
        let startCode: [UInt8] = [0, 0, 0, 1]

        if isKeyframe, let format = CMSampleBufferGetFormatDescription(sampleBuffer) {
            var parameterSetCount = 0
            CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                format,
                parameterSetIndex: 0,
                parameterSetPointerOut: nil,
                parameterSetSizeOut: nil,
                parameterSetCountOut: &parameterSetCount,
                nalUnitHeaderLengthOut: nil
            )
            for index in 0..<parameterSetCount {
                var pointer: UnsafePointer<UInt8>?
                var size = 0
                let status = CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                    format,
                    parameterSetIndex: index,
                    parameterSetPointerOut: &pointer,
                    parameterSetSizeOut: &size,
                    parameterSetCountOut: nil,
                    nalUnitHeaderLengthOut: nil
                )
                guard status == noErr, let pointer else { continue }
                output.append(contentsOf: startCode)
                output.append(pointer, count: size)
            }
        }

        guard let block = CMSampleBufferGetDataBuffer(sampleBuffer) else { throw EncoderError.malformedSample }
        var totalLength = 0
        var dataPointer: UnsafeMutablePointer<Int8>?
        let status = CMBlockBufferGetDataPointer(block, atOffset: 0, lengthAtOffsetOut: nil, totalLengthOut: &totalLength, dataPointerOut: &dataPointer)
        guard status == kCMBlockBufferNoErr, let dataPointer else { throw EncoderError.malformedSample }

        var offset = 0
        let nalLengthSize = 4
        while offset + nalLengthSize <= totalLength {
            var bigEndianLength: UInt32 = 0
            memcpy(&bigEndianLength, dataPointer.advanced(by: offset), nalLengthSize)
            let nalLength = Int(UInt32(bigEndian: bigEndianLength))
            offset += nalLengthSize
            guard nalLength > 0, offset + nalLength <= totalLength else { throw EncoderError.malformedSample }
            output.append(contentsOf: startCode)
            output.append(UnsafeRawPointer(dataPointer.advanced(by: offset)).assumingMemoryBound(to: UInt8.self), count: nalLength)
            offset += nalLength
        }

        return H264AccessUnit(data: output, isKeyframe: isKeyframe)
    }
}

private final class CompletionBox {
    let completion: @Sendable () -> Void
    init(_ completion: @escaping @Sendable () -> Void) { self.completion = completion }
}
