import Foundation

enum VideoMode: String, Codable, Sendable {
    case off
    case thumbnail
    case preFocus = "prefocus"
    case focus
}

struct VideoProfile: Sendable, Equatable {
    let mode: VideoMode
    let bitrate: Int
    let maxFPS: Int
    let keyframeIntervalSeconds: Int
    let maxInFlightFrames: Int
    let maxPendingNetworkBytes: Int
    /// 0 means preserve source size. Otherwise the encoder constrains the output while preserving orientation.
    let targetShortEdge: Int32
    let targetLongEdge: Int32

    static let off = VideoProfile(mode: .off, bitrate: 0, maxFPS: 1,
                                  keyframeIntervalSeconds: 2, maxInFlightFrames: 1,
                                  maxPendingNetworkBytes: 64 * 1024, targetShortEdge: 0, targetLongEdge: 0)

    // Used only when a continuous thumbnail stream is explicitly requested. The Windows card scheduler
    // normally uses low-frequency WDA JPEG snapshots instead, which is cheaper for large farms.
    static let thumbnail = VideoProfile(mode: .thumbnail, bitrate: 180_000, maxFPS: 2,
                                        keyframeIntervalSeconds: 1, maxInFlightFrames: 1,
                                        maxPendingNetworkBytes: 128 * 1024,
                                        targetShortEdge: 180, targetLongEdge: 320)

    static let preFocus = VideoProfile(mode: .preFocus, bitrate: 900_000, maxFPS: 10,
                                       keyframeIntervalSeconds: 1, maxInFlightFrames: 2,
                                       maxPendingNetworkBytes: 256 * 1024,
                                       targetShortEdge: 360, targetLongEdge: 640)

    static let focus = VideoProfile(mode: .focus, bitrate: 5_000_000, maxFPS: 30,
                                    keyframeIntervalSeconds: 1, maxInFlightFrames: 3,
                                    maxPendingNetworkBytes: 512 * 1024,
                                    targetShortEdge: 1080, targetLongEdge: 1920)

    static func profile(for mode: VideoMode) -> VideoProfile {
        switch mode {
        case .off: return .off
        case .thumbnail: return .thumbnail
        case .preFocus: return .preFocus
        case .focus: return .focus
        }
    }
}
