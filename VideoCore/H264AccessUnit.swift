import Foundation

struct H264AccessUnit: Sendable {
    let data: Data
    let isKeyframe: Bool
}
