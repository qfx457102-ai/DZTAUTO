namespace WdaProductionClient;

/// <summary>Owns USB port forwarding and the persistent FastControl connection for one device.</summary>
public sealed class FastControlDeviceSession : IAsyncDisposable
{
    public const ushort DevicePort = 9203;
    private readonly string _udid;
    private readonly ushort _localPort;
    private readonly IUsbPortForwarder _forwarder;
    private readonly FastControlClient _client;
    private IAsyncDisposable? _forward;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FastControlClient Client => _client;

    public FastControlDeviceSession(string udid, ushort localPort, IUsbPortForwarder forwarder, FastControlClient client)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(udid);
        _udid = udid; _localPort = localPort; _forwarder = forwarder ?? throw new ArgumentNullException(nameof(forwarder)); _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public FastControlDeviceSession(string udid, ushort localPort, IUsbPortForwarder forwarder, string? authenticationToken = null)
        : this(udid, localPort, forwarder, new FastControlClient(new FastControlOptions
        {
            Host = "127.0.0.1",
            Port = localPort,
            AuthenticationToken = authenticationToken
        }))
    {
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _forward ??= await _forwarder.ForwardAsync(_udid, DevicePort, _localPort, cancellationToken).ConfigureAwait(false);
            await _client.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (_forward is not null) { await _forward.DisposeAsync().ConfigureAwait(false); _forward = null; }
            throw;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _client.DisposeAsync().ConfigureAwait(false);
            if (_forward is not null) { await _forward.DisposeAsync().ConfigureAwait(false); _forward = null; }
        }
        finally { _gate.Release(); _gate.Dispose(); }
    }
}
