using System.Security.Cryptography;
using System.Text.Json;

namespace WdaProductionClient;

public sealed record MediaImportJob(
    string id,
    string kind,
    string filename,
    string? expectedSHA256,
    long? expectedBytes,
    DateTime createdAt);

public static class MediaJobBuilder
{
    public static async Task<(string ManifestJson, string Sha256, long Bytes)> CreateAsync(
        string sourcePath,
        string jobId,
        string kind,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1024 * 1024,
            options: FileOptions.Asynchronous | FileOptions.SequentialScan);

        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream, cancellationToken);
        var digest = Convert.ToHexString(hash).ToLowerInvariant();
        var info = new FileInfo(sourcePath);
        var job = new MediaImportJob(jobId, kind, info.Name, digest, info.Length, DateTime.UtcNow);
        var json = JsonSerializer.Serialize(job, new JsonSerializerOptions { WriteIndented = true });
        return (json, digest, info.Length);
    }
}
