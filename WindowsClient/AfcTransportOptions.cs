namespace WdaProductionClient;

public sealed class AfcTransportOptions
{
    /// <summary>Directory containing libimobiledevice/libplist native DLLs on Windows.</summary>
    public string? NativeLibraryDirectory { get; init; }

    /// <summary>Binary AFC chunk size. 1 MiB is a good USB throughput/latency compromise.</summary>
    public int BufferSize { get; init; } = 1024 * 1024;

    /// <summary>Retry count for transient USB/AFC session failures.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>Delay before rebuilding the House Arrest/AFC session.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Only USBMux devices are used. Network pairing is intentionally excluded.</summary>
    public bool UsbOnly { get; init; } = true;
}
