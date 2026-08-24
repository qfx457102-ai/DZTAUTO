using System.Text.Json;
using System.Text.Json.Serialization;

namespace WdaProductionClient;

public sealed record FastControlScreenPoints(float Width, float Height);

public sealed record FastControlCapabilities(
    int Protocol,
    int Port,
    string Transport,
    string Executor,
    FastControlScreenPoints ScreenPoints,
    float ScreenScale,
    int Orientation,
    string? ActiveBundleId,
    IReadOnlyList<string> Commands)
{
    public static FastControlCapabilities Parse(ReadOnlyMemory<byte> payload)
    {
        var dto = JsonSerializer.Deserialize<Dto>(payload.Span, JsonOptions)
            ?? throw new InvalidDataException("Empty FastControl capabilities response");
        if (dto.ScreenPoints is null || dto.ScreenPoints.Width <= 0 || dto.ScreenPoints.Height <= 0)
            throw new InvalidDataException("FastControl capabilities are missing screen geometry");
        return new FastControlCapabilities(
            dto.Protocol, dto.Port, dto.Transport ?? string.Empty, dto.Executor ?? string.Empty,
            new FastControlScreenPoints(dto.ScreenPoints.Width, dto.ScreenPoints.Height), dto.ScreenScale,
            dto.Orientation, dto.ActiveBundleId, dto.Commands ?? Array.Empty<string>());
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private sealed class Dto
    {
        public int Protocol { get; set; }
        public int Port { get; set; }
        public string? Transport { get; set; }
        public string? Executor { get; set; }
        public ScreenDto? ScreenPoints { get; set; }
        public float ScreenScale { get; set; }
        public int Orientation { get; set; }
        public string? ActiveBundleId { get; set; }
        public string[]? Commands { get; set; }
    }
    private sealed class ScreenDto { public float Width { get; set; } public float Height { get; set; } }
}
