namespace WdaProductionClient;

/// <summary>Small, low-frequency card preview. CPU-backed bytes are acceptable here because this is deliberately not the hot 30-FPS path.</summary>
public sealed record PreviewFrame(byte[] JpegBytes, int Width, int Height, DateTimeOffset CapturedAt);
