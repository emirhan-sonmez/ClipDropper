using System.Buffers;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Pairing;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Session;

public sealed class PeerSession
{
    private readonly ISessionTransport _transport;
    private readonly IDeviceStore _devices;
    private readonly PairingWindow? _pairing;
    private readonly IRandomSource _random;
    private readonly ISessionHandler _handler;
    private readonly ILog _log;
    private readonly Reassembler _reassembler = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _receiveLock = new(1, 1);
    private SealedChannel? _channel;
    private HelloMessage? _hello;
    private byte[]? _nonceP;
    private int _state;

    public PeerSession(string key, ISessionTransport transport, IDeviceStore devices, PairingWindow? pairing, IRandomSource random, ISessionHandler handler, ILog log)
    {
        Key = key;
        _transport = transport;
        _devices = devices;
        _pairing = pairing;
        _random = random;
        _handler = handler;
        _log = log;
    }

    public string Key { get; }

    public SessionState State => (SessionState)Volatile.Read(ref _state);

    public bool IsAuthenticated => State == SessionState.Authenticated;

    public DeviceRecord? Device { get; private set; }

    public async Task ReceiveFragmentAsync(ReadOnlyMemory<byte> fragment)
    {
        await _receiveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State == SessionState.Closed)
            {
                return;
            }
            var status = _reassembler.Push(fragment.Span, out var message);
            if (status == ReassemblyStatus.ProtocolError)
            {
                Close("invalid fragment");
                return;
            }
            if (status == ReassemblyStatus.Complete)
            {
                await HandleMessageAsync(message).ConfigureAwait(false);
            }
        }
        finally
        {
            _receiveLock.Release();
        }
    }

    public async Task<bool> SendInnerAsync(ReadOnlyMemory<byte> inner, CancellationToken cancellationToken = default)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        var sealedLength = SealedChannel.SealedLength(inner.Length);
        var buffer = ArrayPool<byte>.Shared.Rent(sealedLength);
        try
        {
            if (State != SessionState.Authenticated || _channel is null)
            {
                return false;
            }
            _channel.Seal(inner.Span, buffer);
            await SendFragmentsAsync(buffer.AsMemory(0, sealedLength), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _log.Warn($"Session {Key}: send failed", exception);
            CloseAfterSendFailure();
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            _sendLock.Release();
        }
    }

    public void Close(string reason)
    {
        var previous = (SessionState)Interlocked.Exchange(ref _state, (int)SessionState.Closed);
        if (previous == SessionState.Closed)
        {
            return;
        }
        _log.Info($"Session {Key} closed: {reason}");
        try
        {
            _transport.Disconnect();
        }
        catch (Exception exception)
        {
            _log.Warn($"Session {Key}: disconnect failed", exception);
        }
        _ = ReleaseResourcesAsync();
        _handler.OnClosed(this, reason);
    }

    internal async Task HandleMessageAsync(byte[] message)
    {
        if (message.Length == 0)
        {
            Close("empty message");
            return;
        }
        if (State == SessionState.Authenticated)
        {
            await HandleSealedAsync(message).ConfigureAwait(false);
            return;
        }
        switch ((MessageType)message[0])
        {
            case MessageType.Hello:
                await HandleHelloAsync(message).ConfigureAwait(false);
                break;
            case MessageType.Auth:
                await HandleAuthAsync(message).ConfigureAwait(false);
                break;
            case MessageType.Pair:
                await HandlePairAsync(message).ConfigureAwait(false);
                break;
            default:
                _log.Info($"Session {Key}: ignored message 0x{message[0]:x2} before authentication");
                break;
        }
    }

    private async Task HandleHelloAsync(byte[] message)
    {
        if (!PlainMessages.TryParseHello(message, out var hello))
        {
            Close("malformed HELLO");
            return;
        }
        var device = _devices.Find(Hex.Encode(hello.DeviceId));
        if (device is null)
        {
            _hello = null;
            Interlocked.Exchange(ref _state, (int)SessionState.AwaitingHello);
            await SendPlainAsync(PlainMessages.UnknownDevice()).ConfigureAwait(false);
            return;
        }
        _hello = hello;
        _nonceP = _random.Next(ProtocolIds.NonceSize);
        Interlocked.Exchange(ref _state, (int)SessionState.Challenged);
        await SendPlainAsync(PlainMessages.Challenge(_nonceP)).ConfigureAwait(false);
    }

    private async Task HandleAuthAsync(byte[] message)
    {
        if (!PlainMessages.TryParseAuth(message, out var mac))
        {
            Close("malformed AUTH");
            return;
        }
        var hello = _hello;
        var nonceP = _nonceP;
        var device = hello is null ? null : _devices.Find(Hex.Encode(hello.DeviceId));
        if (State != SessionState.Challenged || hello is null || nonceP is null || device is null)
        {
            await DenyAsync("AUTH without challenge").ConfigureAwait(false);
            return;
        }
        var expected = ProtocolCrypto.AuthMac(device.Key, hello.DeviceId, hello.NonceI, nonceP);
        if (!ProtocolCrypto.MacEquals(expected, mac))
        {
            await DenyAsync("bad AUTH").ConfigureAwait(false);
            return;
        }
        var welcome = ProtocolCrypto.WelcomeMac(device.Key, hello.DeviceId, hello.NonceI, nonceP);
        _channel = SealedChannel.ForPc(ProtocolCrypto.DeriveSessionKeys(device.Key, hello.NonceI, nonceP));
        Device = device;
        _hello = null;
        _nonceP = null;
        await SendPlainAsync(PlainMessages.Welcome(welcome)).ConfigureAwait(false);
        if (Interlocked.CompareExchange(ref _state, (int)SessionState.Authenticated, (int)SessionState.Challenged) != (int)SessionState.Challenged)
        {
            return;
        }
        _log.Info($"Session {Key} authenticated as {device.Name}");
        await RunHandlerAsync(() => _handler.OnAuthenticatedAsync(this)).ConfigureAwait(false);
    }

    private async Task HandlePairAsync(byte[] message)
    {
        if (!PlainMessages.TryParsePair(message, out var pair))
        {
            Close("malformed PAIR");
            return;
        }
        if (_pairing is null)
        {
            await SendPlainAsync(PlainMessages.PairFail(PairFailReason.NoActivePairing)).ConfigureAwait(false);
            return;
        }
        var outcome = _pairing.TryPair(pair);
        _log.Info(outcome.Succeeded ? $"Session {Key}: paired {outcome.Device!.Name}" : $"Session {Key}: pairing refused ({outcome.Response[^1]})");
        await SendPlainAsync(outcome.Response).ConfigureAwait(false);
    }

    private async Task HandleSealedAsync(byte[] message)
    {
        var channel = _channel;
        if (message[0] != (byte)MessageType.Sealed || channel is null)
        {
            Close($"unexpected message 0x{message[0]:x2} after WELCOME");
            return;
        }
        var status = channel.TryOpen(message, out var inner);
        if (status != OpenStatus.Ok)
        {
            Close($"sealed message rejected: {status}");
            return;
        }
        var type = (InnerType)inner[0];
        if (!Enum.IsDefined(type))
        {
            _log.Info($"Session {Key}: ignored inner type 0x{inner[0]:x2}");
            return;
        }
        await RunHandlerAsync(() => _handler.OnInnerMessageAsync(this, type, inner.AsMemory(1))).ConfigureAwait(false);
    }

    private async Task DenyAsync(string reason)
    {
        await SendPlainAsync(PlainMessages.Denied()).ConfigureAwait(false);
        Close(reason);
    }

    private async Task RunHandlerAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log.Error($"Session {Key}: handler failed", exception);
        }
    }

    private async Task SendPlainAsync(byte[] message)
    {
        await _sendLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State == SessionState.Closed)
            {
                return;
            }
            await SendFragmentsAsync(message, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _log.Warn($"Session {Key}: send failed", exception);
            CloseAfterSendFailure();
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task SendFragmentsAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        var chunkSize = _transport.ChunkSize;
        var count = Fragmenter.FragmentCount(message.Length, chunkSize);
        var fragment = ArrayPool<byte>.Shared.Rent(chunkSize + 1);
        try
        {
            for (var index = 0; index < count; index++)
            {
                var length = Fragmenter.WriteFragment(message.Span, index, chunkSize, fragment);
                await _transport.SendFragmentAsync(fragment.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(fragment);
        }
    }

    private void CloseAfterSendFailure() => _ = Task.Run(() => Close("transport failure"));

    private async Task ReleaseResourcesAsync()
    {
        await _receiveLock.WaitAsync().ConfigureAwait(false);
        await _sendLock.WaitAsync().ConfigureAwait(false);
        try
        {
            _reassembler.Dispose();
            _channel?.Dispose();
            _channel = null;
        }
        finally
        {
            _sendLock.Release();
            _receiveLock.Release();
        }
    }
}
