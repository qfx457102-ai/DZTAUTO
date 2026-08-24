import Foundation

enum MediaJobKind: String, Codable, Sendable {
    case photo
    case video
    case file
}

enum MediaJobState: String, Codable, Sendable {
    case queued
    case validating
    case importing
    case completed
    case failed
    case cancelled
}

struct MediaImportJob: Codable, Sendable {
    let id: String
    let kind: MediaJobKind
    let filename: String
    let expectedSHA256: String?
    let expectedBytes: Int64?
    let createdAt: Date
}

struct MediaImportResult: Codable, Sendable {
    let id: String
    let state: MediaJobState
    let filename: String
    let kind: MediaJobKind
    let bytes: Int64?
    let sha256: String?
    let assetLocalIdentifier: String?
    let storedRelativePath: String?
    let errorCode: String?
    let errorMessage: String?
    let completedAt: Date
}

enum MediaJobError: Error, LocalizedError {
    case invalidIdentifier
    case invalidFilename
    case missingPayload
    case sizeMismatch(expected: Int64, actual: Int64)
    case hashMismatch(expected: String, actual: String)
    case fileTooLarge(limit: Int64, actual: Int64)
    case insufficientDisk(required: Int64, available: Int64)
    case unsupportedMediaType
    case photoLibraryDenied
    case cancelled

    var errorDescription: String? {
        switch self {
        case .invalidIdentifier: return "Invalid job identifier"
        case .invalidFilename: return "Invalid filename"
        case .missingPayload: return "Payload file does not exist"
        case let .sizeMismatch(expected, actual): return "Size mismatch: expected \(expected), actual \(actual)"
        case let .hashMismatch(expected, actual): return "SHA-256 mismatch: expected \(expected), actual \(actual)"
        case let .fileTooLarge(limit, actual): return "File exceeds limit \(limit): \(actual)"
        case let .insufficientDisk(required, available): return "Insufficient disk space: required \(required), available \(available)"
        case .unsupportedMediaType: return "Unsupported media type"
        case .photoLibraryDenied: return "Photo library add permission denied"
        case .cancelled: return "Job cancelled"
        }
    }
}
