using System.Runtime.InteropServices;

namespace WdaProductionClient;

/// <summary>
/// Managed owner for the native FFmpeg D3D11VA decoder. Annex-B bytes are parsed natively; decoded
/// frames remain ID3D11Texture2D resources and are dispatched through a capacity-one GPU frame slot.
/// No decoded BGRA byte[] is created on the hot path.
/// </summary>
public sealed unsafe class FfmpegD3D11Decoder : IH264Decoder
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void FrameCallback(IntPtr user, IntPtr texture, int arraySlice, int width, int height, long pts100ns);

    private static class Native
    {
        private const string Dll = "WdaFfmpegD3D11Decoder";
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr wda_decoder_create(FrameCallback callback, IntPtr user);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern int wda_decoder_push(IntPtr decoder, byte* data, int size);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void wda_decoder_flush(IntPtr decoder);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void wda_decoder_destroy(IntPtr decoder);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] internal static extern void wda_d3d11_texture_release(IntPtr texture);
    }

    private readonly LatestD3D11FrameDispatcher _dispatcher;
    private readonly FrameCallback _callback;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IntPtr _decoder;
    private bool _disposed;

    public FfmpegD3D11Decoder(IVideoFrameRenderer renderer)
    {
        _dispatcher = new LatestD3D11FrameDispatcher(renderer);
        _callback = OnFrame;
        _decoder = Native.wda_decoder_create(_callback, IntPtr.Zero);
        if (_decoder == IntPtr.Zero) throw new InvalidOperationException("Failed to create FFmpeg D3D11VA H.264 decoder. Verify D3D11 hardware decoding and pinned FFmpeg runtime DLLs.");
    }

    public async ValueTask PushAnnexBAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        if (data.IsEmpty) return;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            fixed (byte* ptr = data.Span)
            {
                var result = Native.wda_decoder_push(_decoder, ptr, data.Length);
                if (result < 0) throw new IOException($"Native H.264 decoder failed with FFmpeg error {result}.");
            }
        }
        finally { _gate.Release(); }
    }

    public async ValueTask ResetAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            Native.wda_decoder_flush(_decoder);
            await _dispatcher.ResetAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private void OnFrame(IntPtr user, IntPtr texture, int arraySlice, int width, int height, long pts100ns)
    {
        if (texture == IntPtr.Zero) return;
        if (_disposed)
        {
            Native.wda_d3d11_texture_release(texture);
            return;
        }
        _dispatcher.Publish(new D3D11VideoFrame(texture, arraySlice, width, height, pts100ns, Native.wda_d3d11_texture_release));
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            if (_decoder != IntPtr.Zero) { Native.wda_decoder_destroy(_decoder); _decoder = IntPtr.Zero; }
        }
        finally { _gate.Release(); }
        await _dispatcher.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
        GC.KeepAlive(_callback);
    }
}
