namespace WdaProductionClient;

/// <summary>
/// Zero-copy render hand-off. NativeTexture is an ID3D11Texture2D* owned by this frame lease.
/// ArraySlice identifies the D3D11 texture-array element used by FFmpeg D3D11VA.
/// </summary>
public sealed class D3D11VideoFrame : IAsyncDisposable, IDisposable
{
    private readonly Action<IntPtr>? _release;
    private IntPtr _nativeTexture;

    public IntPtr NativeTexture => _nativeTexture;
    public int ArraySlice { get; }
    public int Width { get; }
    public int Height { get; }
    public long PresentationTimestamp100ns { get; }

    public D3D11VideoFrame(IntPtr nativeTexture, int arraySlice, int width, int height, long presentationTimestamp100ns,
        Action<IntPtr>? release = null)
    {
        if (nativeTexture == IntPtr.Zero) throw new ArgumentException("Texture pointer must not be zero.", nameof(nativeTexture));
        if (arraySlice < 0) throw new ArgumentOutOfRangeException(nameof(arraySlice));
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        _nativeTexture = nativeTexture;
        ArraySlice = arraySlice;
        Width = width;
        Height = height;
        PresentationTimestamp100ns = presentationTimestamp100ns;
        _release = release;
    }

    public void Dispose()
    {
        var ptr = Interlocked.Exchange(ref _nativeTexture, IntPtr.Zero);
        if (ptr != IntPtr.Zero) _release?.Invoke(ptr);
        GC.SuppressFinalize(this);
    }

    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
}
