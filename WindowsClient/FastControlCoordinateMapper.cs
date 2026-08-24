namespace WdaProductionClient;

/// <summary>
/// Maps a click inside a letterboxed WinUI video surface into XCTest point coordinates.
/// The caller supplies the actual displayed video content rectangle, not the whole control rectangle.
/// </summary>
public sealed class FastControlCoordinateMapper
{
    public (float X, float Y) Map(
        double pointerX,
        double pointerY,
        double contentLeft,
        double contentTop,
        double contentWidth,
        double contentHeight,
        FastControlScreenPoints devicePoints)
    {
        if (contentWidth <= 0 || contentHeight <= 0) throw new ArgumentOutOfRangeException(nameof(contentWidth));
        if (devicePoints.Width <= 0 || devicePoints.Height <= 0) throw new ArgumentOutOfRangeException(nameof(devicePoints));

        double nx = Math.Clamp((pointerX - contentLeft) / contentWidth, 0.0, 1.0);
        double ny = Math.Clamp((pointerY - contentTop) / contentHeight, 0.0, 1.0);
        return ((float)(nx * devicePoints.Width), (float)(ny * devicePoints.Height));
    }
}
