using System.Text.Json.Serialization;

namespace WdaProductionClient;

public sealed record MediaImportResult(
    string id,
    string state,
    string filename,
    string kind,
    long? bytes,
    string? sha256,
    string? assetLocalIdentifier,
    string? storedRelativePath,
    string? errorCode,
    string? errorMessage,
    DateTime completedAt)
{
    [JsonIgnore]
    public bool IsCompleted => string.Equals(state, "completed", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsTerminal => IsCompleted
        || string.Equals(state, "failed", StringComparison.OrdinalIgnoreCase)
        || string.Equals(state, "cancelled", StringComparison.OrdinalIgnoreCase);
}
