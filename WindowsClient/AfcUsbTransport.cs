using System.Buffers;
using System.Collections.Concurrent;
using System.Text;

namespace WdaProductionClient;

/// <summary>
/// Production House Arrest/AFC transport. Files are streamed directly over USBMux to the
/// target app's Documents container; no WebDriver/base64 expansion is used.
/// </summary>
public sealed class AfcUsbTransport : IMediaDocumentTransport
{
    private readonly AfcTransportOptions _options;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _deviceLocks = new(StringComparer.OrdinalIgnoreCase);

    public AfcUsbTransport(AfcTransportOptions? options = null)
    {
        _options = options ?? new AfcTransportOptions();
        if (_options.BufferSize is < 64 * 1024 or > 8 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(options), "BufferSize must be between 64 KiB and 8 MiB.");
        if (_options.MaxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "MaxAttempts must be >= 1.");

        LibimobiledeviceNative.Initialize(_options.NativeLibraryDirectory);
    }

    public async Task UploadFileAsync(string udid, string bundleId, string localPath, string documentsRelativePath,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        if (!File.Exists(localPath)) throw new FileNotFoundException("Upload source does not exist.", localPath);

        await ExecuteWithRetryAsync(udid, bundleId, cancellationToken, session =>
        {
            UploadFile(session, localPath, NormalizeRemotePath(documentsRelativePath), progress, cancellationToken);
            return 0;
        }).ConfigureAwait(false);
    }

    public async Task UploadTextAsync(string udid, string bundleId, string content, string documentsRelativePath,
        CancellationToken cancellationToken = default)
    {
        await ExecuteWithRetryAsync(udid, bundleId, cancellationToken, session =>
        {
            UploadBytes(session, Encoding.UTF8.GetBytes(content), NormalizeRemotePath(documentsRelativePath), cancellationToken);
            return 0;
        }).ConfigureAwait(false);
    }

    public Task<string> DownloadTextAsync(string udid, string bundleId, string documentsRelativePath,
        CancellationToken cancellationToken = default) =>
        ExecuteWithRetryAsync(udid, bundleId, cancellationToken, session =>
            DownloadText(session, NormalizeRemotePath(documentsRelativePath), cancellationToken));

    public async Task DownloadFileAsync(string udid, string bundleId, string documentsRelativePath, string localPath,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        await ExecuteWithRetryAsync(udid, bundleId, cancellationToken, session =>
        {
            DownloadFile(session, NormalizeRemotePath(documentsRelativePath), localPath, progress, cancellationToken);
            return 0;
        }).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string udid, string bundleId, string documentsRelativePath,
        CancellationToken cancellationToken = default)
    {
        await ExecuteWithRetryAsync(udid, bundleId, cancellationToken, session =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var err = LibimobiledeviceNative.afc_remove_path(session.Afc, NormalizeRemotePath(documentsRelativePath));
            if (err is not LibimobiledeviceNative.AfcError.Success and not LibimobiledeviceNative.AfcError.ObjectNotFound)
                HouseArrestAfcSession.CheckAfc("afc_remove_path", err);
            return 0;
        }).ConfigureAwait(false);
    }

    private async Task<T> ExecuteWithRetryAsync<T>(string udid, string bundleId, CancellationToken cancellationToken,
        Func<HouseArrestAfcSession, T> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(udid);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleId);

        var deviceLock = _deviceLocks.GetOrAdd($"{udid}|{bundleId}", static _ => new SemaphoreSlim(1, 1));
        await deviceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Exception? last = null;
            for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    // Native AFC APIs are synchronous. Isolate them from the UI thread; cancellation is checked
                    // between bounded chunks and before every retry/session rebuild.
                    return await Task.Run(() =>
                    {
                        using var session = new HouseArrestAfcSession(udid, bundleId);
                        return action(session);
                    }, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (attempt < _options.MaxAttempts && IsTransient(ex))
                {
                    last = ex;
                    await Task.Delay(_options.RetryDelay, cancellationToken).ConfigureAwait(false);
                }
            }

            throw last ?? new IOException("AFC operation failed.");
        }
        finally
        {
            deviceLock.Release();
        }
    }

    private static bool IsTransient(Exception ex)
    {
        if (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            return false;
        if (ex is AfcTransportException afc)
        {
            return afc.NativeCode is
                (int)LibimobiledeviceNative.AfcError.ServiceNotConnected or
                (int)LibimobiledeviceNative.AfcError.OpTimeout or
                (int)LibimobiledeviceNative.AfcError.OpWouldBlock or
                (int)LibimobiledeviceNative.AfcError.OpInterrupted or
                (int)LibimobiledeviceNative.AfcError.MuxError or
                -3; // House Arrest connection failure.
        }
        return ex is IOException;
    }

    private void UploadFile(HouseArrestAfcSession session, string localPath, string remotePath,
        IProgress<long>? progress, CancellationToken cancellationToken)
    {
        EnsureParentDirectories(session, remotePath);
        var temporary = remotePath + ".uploading";
        ulong handle = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(_options.BufferSize);
        try
        {
            HouseArrestAfcSession.CheckAfc("afc_file_open(write)",
                LibimobiledeviceNative.afc_file_open(session.Afc, temporary,
                    LibimobiledeviceNative.AfcFileMode.WriteOnlyCreateTruncate, out handle));

            using var source = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                _options.BufferSize, FileOptions.SequentialScan);
            long total = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = source.Read(buffer, 0, _options.BufferSize);
                if (read == 0) break;
                WriteAll(session, handle, buffer, read, cancellationToken);
                total += read;
                progress?.Report(total);
            }

            HouseArrestAfcSession.CheckAfc("afc_file_close", LibimobiledeviceNative.afc_file_close(session.Afc, handle));
            handle = 0;

            RemoveIfExists(session, remotePath);
            HouseArrestAfcSession.CheckAfc("afc_rename_path(commit)",
                LibimobiledeviceNative.afc_rename_path(session.Afc, temporary, remotePath));
        }
        catch
        {
            if (handle != 0) LibimobiledeviceNative.afc_file_close(session.Afc, handle);
            LibimobiledeviceNative.afc_remove_path(session.Afc, temporary);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void UploadBytes(HouseArrestAfcSession session, byte[] bytes, string remotePath,
        CancellationToken cancellationToken)
    {
        EnsureParentDirectories(session, remotePath);
        var temporary = remotePath + ".uploading";
        ulong handle = 0;
        try
        {
            HouseArrestAfcSession.CheckAfc("afc_file_open(write)",
                LibimobiledeviceNative.afc_file_open(session.Afc, temporary,
                    LibimobiledeviceNative.AfcFileMode.WriteOnlyCreateTruncate, out handle));
            WriteAll(session, handle, bytes, bytes.Length, cancellationToken);
            HouseArrestAfcSession.CheckAfc("afc_file_close", LibimobiledeviceNative.afc_file_close(session.Afc, handle));
            handle = 0;

            RemoveIfExists(session, remotePath);
            HouseArrestAfcSession.CheckAfc("afc_rename_path(commit)",
                LibimobiledeviceNative.afc_rename_path(session.Afc, temporary, remotePath));
        }
        catch
        {
            if (handle != 0) LibimobiledeviceNative.afc_file_close(session.Afc, handle);
            LibimobiledeviceNative.afc_remove_path(session.Afc, temporary);
            throw;
        }
    }

    private static unsafe void WriteAll(HouseArrestAfcSession session, ulong handle, byte[] buffer, int count,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        fixed (byte* basePtr = buffer)
        {
            while (offset < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var remaining = count - offset;
                var ptr = new IntPtr(basePtr + offset);
                var err = LibimobiledeviceNative.afc_file_write(session.Afc, handle, ptr, (uint)remaining, out var written);
                HouseArrestAfcSession.CheckAfc("afc_file_write", err);
                if (written == 0) throw new IOException("AFC returned a successful zero-byte write.");
                offset += checked((int)written);
            }
        }
    }

    private unsafe string DownloadText(HouseArrestAfcSession session, string remotePath, CancellationToken cancellationToken)
    {
        ulong handle = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Min(_options.BufferSize, 256 * 1024));
        try
        {
            HouseArrestAfcSession.CheckAfc("afc_file_open(read)",
                LibimobiledeviceNative.afc_file_open(session.Afc, remotePath,
                    LibimobiledeviceNative.AfcFileMode.ReadOnly, out handle));
            using var ms = new MemoryStream();
            fixed (byte* ptr = buffer)
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var err = LibimobiledeviceNative.afc_file_read(session.Afc, handle, new IntPtr(ptr), (uint)buffer.Length, out var read);
                    if (err == LibimobiledeviceNative.AfcError.EndOfData || read == 0) break;
                    HouseArrestAfcSession.CheckAfc("afc_file_read", err);
                    ms.Write(buffer, 0, checked((int)read));
                    if (ms.Length > 16 * 1024 * 1024)
                        throw new InvalidDataException("DownloadText exceeded 16 MiB. Use DownloadFileAsync for large files.");
                }
            }
            return Encoding.UTF8.GetString(ms.GetBuffer(), 0, checked((int)ms.Length));
        }
        finally
        {
            if (handle != 0) LibimobiledeviceNative.afc_file_close(session.Afc, handle);
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private unsafe void DownloadFile(HouseArrestAfcSession session, string remotePath, string localPath,
        IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ulong handle = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(_options.BufferSize);
        var fullLocalPath = Path.GetFullPath(localPath);
        var parent = Path.GetDirectoryName(fullLocalPath);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        var temporary = fullLocalPath + ".downloading";
        try
        {
            HouseArrestAfcSession.CheckAfc("afc_file_open(read)",
                LibimobiledeviceNative.afc_file_open(session.Afc, remotePath,
                    LibimobiledeviceNative.AfcFileMode.ReadOnly, out handle));
            using var destination = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
                _options.BufferSize, FileOptions.SequentialScan);
            long total = 0;
            fixed (byte* ptr = buffer)
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var err = LibimobiledeviceNative.afc_file_read(session.Afc, handle, new IntPtr(ptr), (uint)buffer.Length, out var read);
                    if (err == LibimobiledeviceNative.AfcError.EndOfData || read == 0) break;
                    HouseArrestAfcSession.CheckAfc("afc_file_read", err);
                    destination.Write(buffer, 0, checked((int)read));
                    total += read;
                    progress?.Report(total);
                }
            }
            destination.Flush(flushToDisk: true);
            if (File.Exists(fullLocalPath)) File.Delete(fullLocalPath);
            File.Move(temporary, fullLocalPath);
        }
        catch
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            throw;
        }
        finally
        {
            if (handle != 0) LibimobiledeviceNative.afc_file_close(session.Afc, handle);
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void EnsureParentDirectories(HouseArrestAfcSession session, string remotePath)
    {
        var slash = remotePath.LastIndexOf('/');
        if (slash <= 0) return;
        var parent = remotePath[..slash];
        var current = string.Empty;
        foreach (var segment in parent.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current += "/" + segment;
            var err = LibimobiledeviceNative.afc_make_directory(session.Afc, current);
            if (err is not LibimobiledeviceNative.AfcError.Success and not LibimobiledeviceNative.AfcError.ObjectExists)
                HouseArrestAfcSession.CheckAfc("afc_make_directory", err);
        }
    }

    private static void RemoveIfExists(HouseArrestAfcSession session, string remotePath)
    {
        var err = LibimobiledeviceNative.afc_remove_path(session.Afc, remotePath);
        if (err is not LibimobiledeviceNative.AfcError.Success and not LibimobiledeviceNative.AfcError.ObjectNotFound)
            HouseArrestAfcSession.CheckAfc("afc_remove_path(replace)", err);
    }

    private static string NormalizeRemotePath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var normalized = relativePath.Replace('\\', '/').Trim();
        if (normalized.StartsWith('/')) normalized = normalized.TrimStart('/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p is "." or ".." || p.IndexOf('\0') >= 0))
            throw new ArgumentException("Invalid Documents-relative path.", nameof(relativePath));
        return "/" + string.Join('/', parts);
    }
}
