import Foundation

struct VideoConfiguration: Sendable {
    let port: UInt16
    let controlPort: UInt16
    let thumbnailPort: UInt16
    let initialProfile: VideoProfile

    static let productionDefault = VideoConfiguration(
        port: 9200,
        controlPort: 9201,
        thumbnailPort: 9202,
        initialProfile: .focus
    )
}
