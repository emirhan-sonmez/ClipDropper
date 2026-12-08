using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using ClipDropper.App.Platform;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Session;
using ClipDropper.Core.Sync;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace ClipDropper.App.Ble;

internal sealed class GattLink : ISessionTransport
{
    private static readonly TimeSpan SubscriptionWait = TimeSpan.FromSeconds(2);
    private readonly GattSession _session;
    private readonly GattLocalCharacteristic _tx;
    private readonly SyncHub _hub;
    private readonly Channel<PendingWrite> _writes = Channel.CreateUnbounded<PendingWrite>(new UnboundedChannelOptions { SingleReader = true });
    private GattSubscribedClient? _client;

    public GattLink(string key, GattSession session, GattLocalCharacteristic tx, SyncHub hub)
    {
        Key = key;
        _session = session;
        _tx = tx;
        _hub = hub;
        _ = Task.Run(PumpAsync);
    }

    public string Key { get; }

    public int ChunkSize => Fragmenter.ChunkSizeForMtu(_session.MaxPduSize);

    public void Enqueue(GattWriteRequestedEventArgs args) =>
        _writes.Writer.TryWrite(new PendingWrite(args, args.GetDeferral()));

    public void Complete() => _writes.Writer.TryComplete();

    public void ForgetClient() => _client = null;

    public async ValueTask SendFragmentAsync(ReadOnlyMemory<byte> fragment, CancellationToken cancellationToken)
    {
        var client = await FindClientAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new IOException($"{Key} is not subscribed to notifications");
        if (!MemoryMarshal.TryGetArray(fragment, out var segment) || segment.Array is null)
        {
            segment = new ArraySegment<byte>(fragment.ToArray());
        }
        var result = await _tx.NotifyValueAsync(segment.Array!.AsBuffer(segment.Offset, segment.Count), client).AsTask(cancellationToken).ConfigureAwait(false);
        if (result.Status != GattCommunicationStatus.Success)
        {
            _client = null;
            throw new IOException($"Notify to {Key} failed: {result.Status}");
        }
    }

    public void Disconnect() => _client = null;

    private async Task<GattSubscribedClient?> FindClientAsync(CancellationToken cancellationToken)
    {
        if (_client is not null)
        {
            return _client;
        }
        var deadline = DateTime.UtcNow + SubscriptionWait;
        while (true)
        {
            _client = _tx.SubscribedClients.FirstOrDefault(c => c.Session.DeviceId.Id == Key);
            if (_client is not null || DateTime.UtcNow >= deadline)
            {
                return _client;
            }
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PumpAsync()
    {
        await foreach (var pending in _writes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await ProcessAsync(pending.Args).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                AppLog.Instance.Error($"GATT write from {Key} failed", exception);
            }
            finally
            {
                pending.Deferral.Complete();
            }
        }
    }

    private async Task ProcessAsync(GattWriteRequestedEventArgs args)
    {
        var request = await args.GetRequestAsync();
        if (request is null)
        {
            return;
        }
        var length = (int)request.Value.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        try
        {
            request.Value.CopyTo(0, buffer, 0, length);
            if (request.Option == GattWriteOption.WriteWithResponse)
            {
                request.Respond();
            }
            await _hub.ReceiveAsync(Key, this, buffer.AsMemory(0, length)).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private sealed record PendingWrite(GattWriteRequestedEventArgs Args, Windows.Foundation.Deferral Deferral);
}
