using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace WdaProductionClient;

/// <summary>Controls the ReplayKit encoder profile on TCP 9201. Short-lived connections make profile changes recoverable after USB forwarding resets.</summary>
public sealed class VideoStreamControlClient
{
    private readonly string _host;
    private readonly int _port;
    private readonly TimeSpan _timeout;

    public VideoStreamControlClient(string host = "127.0.0.1", int port = 9201, TimeSpan? timeout = null)
    {
        if (port is <= 0 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        _host = host;
        _port = port;
        _timeout = timeout ?? TimeSpan.FromSeconds(2);
    }

    public async Task SetModeAsync(DeviceVideoMode mode, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_timeout);
        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(_host, _port, cts.Token).ConfigureAwait(false);
        await using var stream = client.GetStream();
        var wireMode = mode switch
        {
            DeviceVideoMode.Off => "off",
            DeviceVideoMode.Thumbnail => "thumbnail",
            DeviceVideoMode.PreFocus => "prefocus",
            DeviceVideoMode.Focus => "focus",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var request = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { mode = wireMode }) + "\n");
        await stream.WriteAsync(request, cts.Token).ConfigureAwait(false);
        await stream.FlushAsync(cts.Token).ConfigureAwait(false);

        var line = await ReadLineAsync(stream, 4096, cts.Token).ConfigureAwait(false);
        using var reply = JsonDocument.Parse(line);
        if (!reply.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean())
        {
            var error = reply.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "unknown error";
            throw new IOException($"Video mode change failed: {error}");
        }
    }

    private static async Task<byte[]> ReadLineAsync(NetworkStream stream, int maxBytes, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        var one = new byte[1];
        while (ms.Length < maxBytes)
        {
            var read = await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new IOException("Video control endpoint closed without a complete response.");
            if (one[0] == (byte)'\n') return ms.ToArray();
            ms.WriteByte(one[0]);
        }
        throw new IOException("Video control response exceeded the maximum line length.");
    }
}
