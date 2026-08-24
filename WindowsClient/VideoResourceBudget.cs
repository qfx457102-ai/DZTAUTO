namespace WdaProductionClient;

public sealed class VideoResourceBudget
{
    public int MaxFocusStreams { get; init; } = 1;
    public int MaxPreFocusStreams { get; init; } = 2;
    public int MaxVisibleThumbnailRefreshes { get; init; } = 12;
    public TimeSpan ThumbnailInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan HoverThumbnailInterval { get; init; } = TimeSpan.FromMilliseconds(350);
    public TimeSpan ModeDebounce { get; init; } = TimeSpan.FromMilliseconds(120);

    public void Validate()
    {
        if (MaxFocusStreams < 1) throw new InvalidOperationException("At least one focus stream is required.");
        if (MaxPreFocusStreams < 0 || MaxVisibleThumbnailRefreshes < 0) throw new InvalidOperationException("Budgets cannot be negative.");
        if (ThumbnailInterval <= TimeSpan.Zero || HoverThumbnailInterval <= TimeSpan.Zero)
            throw new InvalidOperationException("Thumbnail intervals must be positive.");
    }
}
