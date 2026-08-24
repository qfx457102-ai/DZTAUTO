import Foundation
import Photos

final class PhotoLibraryImporter {
    func ensureAddAuthorization() async throws {
        let current = PHPhotoLibrary.authorizationStatus(for: .addOnly)
        if current == .authorized || current == .limited { return }
        let status = await withCheckedContinuation { continuation in
            PHPhotoLibrary.requestAuthorization(for: .addOnly) { continuation.resume(returning: $0) }
        }
        guard status == .authorized || status == .limited else { throw MediaJobError.photoLibraryDenied }
    }

    func importAsset(from url: URL, kind: MediaJobKind) async throws -> String {
        try await ensureAddAuthorization()
        return try await withCheckedThrowingContinuation { continuation in
            var localIdentifier: String?
            PHPhotoLibrary.shared().performChanges({
                let request: PHAssetChangeRequest?
                switch kind {
                case .photo:
                    request = PHAssetChangeRequest.creationRequestForAssetFromImage(atFileURL: url)
                case .video:
                    request = PHAssetChangeRequest.creationRequestForAssetFromVideo(atFileURL: url)
                case .file:
                    request = nil
                }
                localIdentifier = request?.placeholderForCreatedAsset?.localIdentifier
            }) { success, error in
                if let error { continuation.resume(throwing: error); return }
                guard success, let localIdentifier else {
                    continuation.resume(throwing: MediaJobError.unsupportedMediaType)
                    return
                }
                continuation.resume(returning: localIdentifier)
            }
        }
    }
}
