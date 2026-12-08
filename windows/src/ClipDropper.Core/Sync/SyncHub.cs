using System.Collections.Concurrent;
using System.Text;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Pairing;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Session;

namespace ClipDropper.Core.Sync;

public sealed partial class SyncHub : ISessionHandler, IAsyncDisposable
{
    private const string LargeTextName = "Clipboard.txt";
    private const string TextMime = "text/plain; charset=utf-8";
    private readonly ConcurrentDictionary<string, PeerSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, BleBlobReceiver> _receivers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _bleSends = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _delivered = new(StringComparer.Ordinal);
    private readonly SyncHubOptions _options;
    private readonly IDeviceStore _devices;
    private readonly PairingWindow _pairing;
    private readonly IHubHost _host;
    private readonly TimeProvider _time;
    private readonly IRandomSource _random;
    private readonly ILog _log;
    private readonly RecentIdSet _received;
    private readonly Lock _pendingGate = new();
    private ITimer? _pingTimer;
    private string? _pendingText;
    private DateTimeOffset _pendingTextAt;
    private int _activeTransfers;

    public SyncHub(SyncHubOptions options, IDeviceStore devices, PairingWindow pairing, IHubHost host, TimeProvider time, IRandomSource random, ILog log)
    {
        _options = options;
        _devices = devices;
        _pairing = pairing;
        _host = host;
        _time = time;
        _random = random;
        _log = log;
        Outgoing = new OutgoingBlobStore(time, log);
        _received = new RecentIdSet(time, OutgoingBlobStore.Lifetime, 512);
        _devices.Changed += OnDevicesChanged;
    }

    public event Action? SessionsChanged;

    public event Action<bool>? BusyChanged;

    public event Action<Offer>? OfferDelivered;

    public OutgoingBlobStore Outgoing { get; }

    public ClipboardEchoGuard EchoGuard { get; } = new();

    public bool IsBusy => Volatile.Read(ref _activeTransfers) > 0;

    public IReadOnlyList<DeviceRecord> ConnectedDevices =>
        [.. _sessions.Values.Where(s => s.IsAuthenticated && s.Device is not null).Select(s => s.Device!).DistinctBy(d => d.Id)];

    public void Start()
    {
        _pingTimer ??= _time.CreateTimer(_ => _ = PingAllSafeAsync(), null, _options.PingInterval, _options.PingInterval);
    }

    public PeerSession Attach(string key, ISessionTransport transport) =>
        _sessions.GetOrAdd(key, k => new PeerSession(k, transport, _devices, _pairing, _random, this, _log));

    public Task ReceiveAsync(string key, ISessionTransport transport, ReadOnlyMemory<byte> fragment) =>
        Attach(key, transport).ReceiveFragmentAsync(fragment);

    public void Detach(string key, string reason)
    {
        if (_sessions.TryGetValue(key, out var session))
        {
            session.Close(reason);
        }
    }

    public async Task<int> SendTextAsync(string text, CancellationToken cancellationToken = default)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        if (byteCount > ProtocolIds.MaxBleTextBytes)
        {
            var path = await WriteTempTextAsync(text, cancellationToken).ConfigureAwait(false);
            await SendFileAsync(path, BlobKinds.Text, LargeTextName, TextMime, ownsFile: true, cancellationToken).ConfigureAwait(false);
            return AuthenticatedSessions().Count;
        }
        var inner = InnerCodec.Text(text);
        var delivered = await BroadcastAsync(inner, cancellationToken).ConfigureAwait(false);
        lock (_pendingGate)
        {
            _pendingText = delivered == 0 ? text : null;
            _pendingTextAt = _time.GetUtcNow();
        }
        return delivered;
    }

    public async Task<Offer> SendFileAsync(string path, string kind, string name, string mime, bool ownsFile, CancellationToken cancellationToken = default)
    {
        var offer = await OutgoingBlobStore.CreateOfferAsync(path, kind, name, mime, cancellationToken).ConfigureAwait(false);
        Outgoing.Add(offer, path, ownsFile);
        if (kind != BlobKinds.Text)
        {
            lock (_pendingGate)
            {
                _pendingText = null;
            }
        }
        await BroadcastAsync(InnerCodec.Offer(InnerType.Offer, offer), cancellationToken).ConfigureAwait(false);
        return offer;
    }

    public Task BroadcastEndpointAsync()
    {
        var endpoint = _host.CurrentEndpoint();
        return endpoint is null ? Task.CompletedTask : BroadcastAsync(InnerCodec.Endpoint(endpoint), CancellationToken.None);
    }

    public Task PingAllAsync() => BroadcastAsync(InnerCodec.Empty(InnerType.Ping), CancellationToken.None);

    public IDisposable BeginTransfer()
    {
        if (Interlocked.Increment(ref _activeTransfers) == 1)
        {
            BusyChanged?.Invoke(true);
        }
        return new TransferScope(this);
    }

    public async Task OnAuthenticatedAsync(PeerSession session)
    {
        foreach (var other in _sessions.Values.Where(s => s != session && s.Device?.Id == session.Device?.Id).ToList())
        {
            other.Close("replaced by a newer session");
        }
        SessionsChanged?.Invoke();
        var endpoint = _host.CurrentEndpoint();
        if (endpoint is not null)
        {
            await session.SendInnerAsync(InnerCodec.Endpoint(endpoint)).ConfigureAwait(false);
        }
        await FlushPendingAsync(session).ConfigureAwait(false);
    }

    public void OnClosed(PeerSession session, string reason)
    {
        _sessions.TryRemove(new KeyValuePair<string, PeerSession>(session.Key, session));
        if (_receivers.TryRemove(session.Key, out var receiver))
        {
            _ = DisposeReceiverAsync(receiver);
        }
        var prefix = session.Key + "|";
        foreach (var pair in _bleSends.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            pair.Value.Cancel();
        }
        foreach (var key in _receiveScopes.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            if (_receiveScopes.TryRemove(key, out var scope))
            {
                scope.Dispose();
            }
        }
        SessionsChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _devices.Changed -= OnDevicesChanged;
        if (_pingTimer is not null)
        {
            await _pingTimer.DisposeAsync().ConfigureAwait(false);
        }
        foreach (var session in _sessions.Values.ToList())
        {
            session.Close("shutting down");
        }
        Outgoing.Clear();
    }

    private async Task FlushPendingAsync(PeerSession session)
    {
        string? text;
        lock (_pendingGate)
        {
            text = _pendingText is not null && _time.GetUtcNow() - _pendingTextAt < OutgoingBlobStore.Lifetime ? _pendingText : null;
            _pendingText = null;
        }
        if (text is not null)
        {
            await session.SendInnerAsync(InnerCodec.Text(text)).ConfigureAwait(false);
        }
        foreach (var blob in Outgoing.Active().Where(b => !_delivered.ContainsKey(b.Offer.Id)))
        {
            await session.SendInnerAsync(InnerCodec.Offer(InnerType.Offer, blob.Offer)).ConfigureAwait(false);
        }
    }

    private List<PeerSession> AuthenticatedSessions() => [.. _sessions.Values.Where(s => s.IsAuthenticated)];

    private async Task<int> BroadcastAsync(byte[] inner, CancellationToken cancellationToken)
    {
        var delivered = 0;
        foreach (var session in AuthenticatedSessions())
        {
            if (await session.SendInnerAsync(inner, cancellationToken).ConfigureAwait(false))
            {
                delivered++;
            }
        }
        return delivered;
    }

    private async Task PingAllSafeAsync()
    {
        try
        {
            Outgoing.Sweep();
            await PingAllAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log.Error("Ping round failed", exception);
        }
    }

    private async Task<string> WriteTempTextAsync(string text, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_options.OutgoingTempFolder);
        var path = Path.Combine(_options.OutgoingTempFolder, BlobIds.New() + ".txt");
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        return path;
    }

    private void OnDevicesChanged()
    {
        foreach (var session in _sessions.Values.ToList())
        {
            if (session.Device is { } device && _devices.Find(device.Id) is null)
            {
                session.Close("device removed");
            }
        }
        SessionsChanged?.Invoke();
    }

    private async Task DisposeReceiverAsync(BleBlobReceiver receiver)
    {
        try
        {
            await receiver.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log.Warn("Could not clean up an interrupted BLE transfer", exception);
        }
    }

    private void EndTransfer()
    {
        if (Interlocked.Decrement(ref _activeTransfers) == 0)
        {
            BusyChanged?.Invoke(false);
        }
    }

    private sealed class TransferScope(SyncHub owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.EndTransfer();
            }
        }
    }
}
