namespace WdaProductionClient;

/// <summary>
/// Renderer contract for a decoded D3D11 texture. Implementations should present on the UI/render
/// thread and return only after ownership of the frame can be released.
/// </summary>
public interface IVideoFrameRenderer
{
    ValueTask RenderAsync(D3D11VideoFrame frame, CancellationToken cancellationToken);
    ValueTask ResetAsync(CancellationToken cancellationToken);
}
