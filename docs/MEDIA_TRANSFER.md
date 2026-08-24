# Production media/file transfer

## Why there is no permanent HTTP upload server

An iOS host application is normally suspended after automation switches to another app. A TCP/HTTP listener owned by the host therefore cannot be treated as a reliable production file-transfer daemon. Large payload transport is separated from media import:

1. Windows transfers files to `DZTAUTO`'s Documents container over the device USB file service (House Arrest/AFC). Appium XCUITest `mobile: pushFile` is one compatible implementation.
2. A small JSON manifest is written to `Documents/MediaInbox/<job-id>.json` and the binary payload to `Documents/MediaInbox/<job-id>.payload`.
3. WDA activates `DZTAUTO` or opens `dztauto://import?job=<job-id>`.
4. The host validates size, free disk, filename, optional SHA-256, then imports photo/video with PhotoKit or moves a generic file into `Documents/Files`.
5. The result is atomically written to `Documents/MediaResults/<job-id>.json`.
6. Windows reads the result over the same USB file channel and then resumes/activates the target app.

This avoids holding a 100 MB–8 GB video in RAM and keeps transfer independent from foreground/background app scheduling.

## Manifest

```json
{
  "id": "job-20260821-0001",
  "kind": "video",
  "filename": "upload.mp4",
  "expectedSHA256": "lowercase-hex-sha256-or-null",
  "expectedBytes": 123456789,
  "createdAt": "2026-08-21T03:00:00Z"
}
```

`kind` is `photo`, `video`, or `file`.

## Result

```json
{
  "id": "job-20260821-0001",
  "state": "completed",
  "filename": "upload.mp4",
  "kind": "video",
  "bytes": 123456789,
  "sha256": "...",
  "assetLocalIdentifier": "...",
  "storedRelativePath": null,
  "errorCode": null,
  "errorMessage": null,
  "completedAt": "2026-08-21T03:02:00Z"
}
```

For generic files, `storedRelativePath` is populated and the file remains under `Documents/Files`.

## Cancellation

Create `Documents/MediaCancelled/<job-id>.cancel`. Cancellation is checked before hashing and before PhotoKit import. If PhotoKit has already committed an asset, cancellation cannot roll back that completed system transaction.

## Limits

- Single importer job at a time, by design.
- Default hard payload limit: 8 GiB.
- At least 512 MiB is reserved after staging/import validation.
- SHA-256 reads in 1 MiB chunks.
- File names and job ids are sanitized to prevent path traversal.
- Result writes are atomic.


## Direct WinUI transport

`WindowsClient/AfcUsbTransport.cs` now implements the binary transport directly through House Arrest/AFC. See `AFC_WINDOWS.md`. The higher-level `ProductionMediaService` stages the payload and manifest, invokes an `IMediaHostActivator` implemented by your WDA layer, polls the result JSON, and surfaces a typed terminal result.
