import Foundation

final class MediaImportCoordinator: @unchecked Sendable {
    static let shared = MediaImportCoordinator()

    struct Limits: Sendable {
        let maxFileBytes: Int64
        let minimumFreeSpaceAfterImport: Int64
        static let production = Limits(maxFileBytes: 8 * 1024 * 1024 * 1024, minimumFreeSpaceAfterImport: 512 * 1024 * 1024)
    }

    private let storage = MediaStorage.shared
    private let importer = PhotoLibraryImporter()
    private let queue = DispatchQueue(label: "wda.media.import", qos: .userInitiated)
    private let limits = Limits.production
    private let fileManager = FileManager.default
    private var activeJobID: String?

    private init() {}

    var isBusy: Bool { queue.sync { activeJobID != nil } }

    func processPending(jobID: String? = nil, completion: @escaping @Sendable (MediaImportResult) -> Void) {
        queue.async { [weak self] in
            guard let self else { return }
            do {
                let id = try jobID.map { try self.storage.validateJobID($0) } ?? self.nextPendingJobID()
                guard let id else { return }
                guard self.activeJobID == nil else { return }
                self.activeJobID = id
                Task {
                    let result = await self.process(jobID: id)
                    self.queue.async {
                        self.activeJobID = nil
                        completion(result)
                    }
                }
            } catch {
                let result = self.failureResult(id: jobID ?? "unknown", error: error)
                completion(result)
            }
        }
    }

    private func nextPendingJobID() throws -> String? {
        let urls = try fileManager.contentsOfDirectory(at: storage.inboxURL, includingPropertiesForKeys: [.contentModificationDateKey])
            .filter { $0.pathExtension.lowercased() == "json" }
            .sorted { lhs, rhs in
                let l = (try? lhs.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
                let r = (try? rhs.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
                return l < r
            }
        return urls.first.map { $0.deletingPathExtension().lastPathComponent }
    }

    private func process(jobID: String) async -> MediaImportResult {
        let manifestURL = storage.manifestURL(jobID: jobID)
        let payloadURL = storage.payloadURL(jobID: jobID)
        do {
            let manifestData = try Data(contentsOf: manifestURL, options: [.mappedIfSafe])
            let decoder = JSONDecoder(); decoder.dateDecodingStrategy = .iso8601
            let job = try decoder.decode(MediaImportJob.self, from: manifestData)
            _ = try storage.validateJobID(job.id)
            let filename = try storage.safeFilename(job.filename)
            guard job.id == jobID else { throw MediaJobError.invalidIdentifier }
            guard fileManager.fileExists(atPath: payloadURL.path) else { throw MediaJobError.missingPayload }
            if fileManager.fileExists(atPath: storage.cancelURL(jobID: jobID).path) { throw MediaJobError.cancelled }

            let attrs = try fileManager.attributesOfItem(atPath: payloadURL.path)
            let bytes = (attrs[.size] as? NSNumber)?.int64Value ?? 0
            if bytes > limits.maxFileBytes { throw MediaJobError.fileTooLarge(limit: limits.maxFileBytes, actual: bytes) }
            if let expected = job.expectedBytes, expected != bytes { throw MediaJobError.sizeMismatch(expected: expected, actual: bytes) }
            let available = storage.availableCapacity()
            if available > 0 && available - bytes < limits.minimumFreeSpaceAfterImport {
                throw MediaJobError.insufficientDisk(required: bytes + limits.minimumFreeSpaceAfterImport, available: available)
            }

            if fileManager.fileExists(atPath: storage.cancelURL(jobID: jobID).path) { throw MediaJobError.cancelled }
            let digest = try FileDigest.sha256(url: payloadURL)
            if let expected = job.expectedSHA256?.lowercased(), expected != digest.lowercased() {
                throw MediaJobError.hashMismatch(expected: expected, actual: digest)
            }

            var assetID: String?
            var storedPath: String?
            switch job.kind {
            case .photo, .video:
                if fileManager.fileExists(atPath: storage.cancelURL(jobID: jobID).path) { throw MediaJobError.cancelled }
                assetID = try await importer.importAsset(from: payloadURL, kind: job.kind)
            case .file:
                let destination = uniqueDestination(filename: filename)
                try fileManager.moveItem(at: payloadURL, to: destination)
                storedPath = "Files/\(destination.lastPathComponent)"
            }

            let result = MediaImportResult(id: job.id, state: .completed, filename: filename, kind: job.kind, bytes: bytes, sha256: digest, assetLocalIdentifier: assetID, storedRelativePath: storedPath, errorCode: nil, errorMessage: nil, completedAt: Date())
            try persist(result)
            cleanup(jobID: jobID, removePayload: job.kind != .file)
            return result
        } catch {
            let result = failureResult(id: jobID, error: error)
            try? persist(result)
            cleanup(jobID: jobID, removePayload: false)
            return result
        }
    }

    private func uniqueDestination(filename: String) -> URL {
        let original = storage.filesURL.appendingPathComponent(filename)
        if !fileManager.fileExists(atPath: original.path) { return original }
        let base = original.deletingPathExtension().lastPathComponent
        let ext = original.pathExtension
        for n in 1...10_000 {
            let candidateName = ext.isEmpty ? "\(base)-\(n)" : "\(base)-\(n).\(ext)"
            let candidate = storage.filesURL.appendingPathComponent(candidateName)
            if !fileManager.fileExists(atPath: candidate.path) { return candidate }
        }
        return storage.filesURL.appendingPathComponent(UUID().uuidString + (ext.isEmpty ? "" : ".\(ext)"))
    }

    private func persist(_ result: MediaImportResult) throws {
        let encoder = JSONEncoder(); encoder.outputFormatting = [.prettyPrinted, .sortedKeys]; encoder.dateEncodingStrategy = .iso8601
        let data = try encoder.encode(result)
        let destination = storage.resultURL(jobID: result.id)
        let temporary = destination.appendingPathExtension("tmp")
        try data.write(to: temporary, options: .atomic)
        if fileManager.fileExists(atPath: destination.path) { try fileManager.removeItem(at: destination) }
        try fileManager.moveItem(at: temporary, to: destination)
    }

    private func cleanup(jobID: String, removePayload: Bool) {
        try? fileManager.removeItem(at: storage.manifestURL(jobID: jobID))
        try? fileManager.removeItem(at: storage.cancelURL(jobID: jobID))
        if removePayload { try? fileManager.removeItem(at: storage.payloadURL(jobID: jobID)) }
    }

    private func failureResult(id: String, error: Error) -> MediaImportResult {
        let code: String
        if error is MediaJobError { code = String(describing: error).components(separatedBy: "(").first ?? "media_error" }
        else { code = "system_error" }
        return MediaImportResult(id: id, state: error is MediaJobError && (error as? MediaJobError)?.localizedDescription == MediaJobError.cancelled.localizedDescription ? .cancelled : .failed, filename: "", kind: .file, bytes: nil, sha256: nil, assetLocalIdentifier: nil, storedRelativePath: nil, errorCode: code, errorMessage: error.localizedDescription, completedAt: Date())
    }
}
