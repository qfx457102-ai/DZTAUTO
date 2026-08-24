import Foundation

final class MediaStorage: @unchecked Sendable {
    static let shared = MediaStorage()

    let documentsURL: URL
    let inboxURL: URL
    let resultsURL: URL
    let filesURL: URL
    let cancelledURL: URL

    private init(fileManager: FileManager = .default) {
        documentsURL = fileManager.urls(for: .documentDirectory, in: .userDomainMask)[0]
        inboxURL = documentsURL.appendingPathComponent("MediaInbox", isDirectory: true)
        resultsURL = documentsURL.appendingPathComponent("MediaResults", isDirectory: true)
        filesURL = documentsURL.appendingPathComponent("Files", isDirectory: true)
        cancelledURL = documentsURL.appendingPathComponent("MediaCancelled", isDirectory: true)
        try? prepareDirectories(fileManager: fileManager)
    }

    func prepareDirectories(fileManager: FileManager = .default) throws {
        for url in [inboxURL, resultsURL, filesURL, cancelledURL] {
            try fileManager.createDirectory(at: url, withIntermediateDirectories: true)
        }
    }

    func validateJobID(_ value: String) throws -> String {
        let allowed = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.")
        guard !value.isEmpty,
              value.count <= 128,
              value.unicodeScalars.allSatisfy({ allowed.contains($0) }),
              value != ".", value != ".." else {
            throw MediaJobError.invalidIdentifier
        }
        return value
    }

    func safeFilename(_ value: String) throws -> String {
        let last = URL(fileURLWithPath: value).lastPathComponent
        guard !last.isEmpty,
              last == value,
              last != ".", last != "..",
              !last.contains("/"), !last.contains("\\"),
              last.utf8.count <= 255 else {
            throw MediaJobError.invalidFilename
        }
        return last
    }

    func manifestURL(jobID: String) -> URL { inboxURL.appendingPathComponent("\(jobID).json") }
    func payloadURL(jobID: String) -> URL { inboxURL.appendingPathComponent("\(jobID).payload") }
    func resultURL(jobID: String) -> URL { resultsURL.appendingPathComponent("\(jobID).json") }
    func cancelURL(jobID: String) -> URL { cancelledURL.appendingPathComponent("\(jobID).cancel") }

    func availableCapacity() -> Int64 {
        let values = try? documentsURL.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey])
        return values?.volumeAvailableCapacityForImportantUsage ?? 0
    }
}
