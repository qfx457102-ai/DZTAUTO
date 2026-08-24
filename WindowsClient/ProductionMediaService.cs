using System.Text.Json;

namespace WdaProductionClient;

public sealed class ProductionMediaService
{
    private readonly ProductionMediaUploader _uploader;
    private readonly IMediaHostActivator _activator;
    private readonly IMediaDocumentTransport _transport;

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(300);
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public ProductionMediaService(IMediaDocumentTransport transport, IMediaHostActivator activator)
    {
        _transport = transport;
        _activator = activator;
        _uploader = new ProductionMediaUploader(transport);
    }

    public async Task<MediaImportResult> ImportAsync(
        string udid,
        string localPath,
        string kind,
        IProgress<long>? uploadProgress = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var jobId = await _uploader.StageAsync(udid, localPath, kind, uploadProgress, cancellationToken).ConfigureAwait(false);

        try
        {
            await _activator.ActivateAsync(udid, ProductionMediaUploader.HostBundleId, jobId, cancellationToken)
                .ConfigureAwait(false);
            return await WaitForResultAsync(udid, jobId, timeout ?? DefaultTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { await _uploader.CancelAsync(udid, jobId, CancellationToken.None).ConfigureAwait(false); } catch { }
            throw;
        }
    }

    public async Task<MediaImportResult> WaitForResultAsync(
        string udid,
        string jobId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        while (true)
        {
            linked.Token.ThrowIfCancellationRequested();
            try
            {
                var json = await _uploader.GetResultJsonAsync(udid, jobId, linked.Token).ConfigureAwait(false);
                var result = JsonSerializer.Deserialize<MediaImportResult>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (result is null)
                    throw new InvalidDataException($"Empty media result for {jobId}.");
                if (!result.IsTerminal)
                {
                    await Task.Delay(PollInterval, linked.Token).ConfigureAwait(false);
                    continue;
                }
                if (!result.IsCompleted)
                    throw new MediaImportFailedException(result);
                return result;
            }
            catch (AfcTransportException ex) when (ex.NativeCode == (int)LibimobiledeviceNative.AfcError.ObjectNotFound)
            {
                await Task.Delay(PollInterval, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Media import job {jobId} did not complete within {timeout}.");
            }
        }
    }

    public async Task CleanupJobAsync(string udid, string jobId, CancellationToken cancellationToken = default)
    {
        var paths = new[]
        {
            $"MediaInbox/{jobId}.payload",
            $"MediaInbox/{jobId}.json",
            $"MediaResults/{jobId}.json",
            $"MediaCancelled/{jobId}.cancel"
        };

        foreach (var path in paths)
        {
            try
            {
                await _transport.DeleteAsync(udid, ProductionMediaUploader.HostBundleId, path, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (AfcTransportException ex) when (ex.NativeCode == (int)LibimobiledeviceNative.AfcError.ObjectNotFound)
            {
            }
        }
    }
}

public sealed class MediaImportFailedException : IOException
{
    public MediaImportResult Result { get; }

    public MediaImportFailedException(MediaImportResult result)
        : base($"Media import {result.id} ended as '{result.state}': {result.errorCode} {result.errorMessage}".Trim())
    {
        Result = result;
    }
}
