using ClipDropper.Core.Crypto;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Sync;

namespace ClipDropper.Core.Tests;

internal sealed class SimulatedIphone : IDisposable
{
    private readonly SyncHub _hub;
    private readonly byte[] _deviceId;
    private readonly byte[] _deviceKey;
    private SealedChannel? _channel;
    private int _consumed;

    public SimulatedIphone(SyncHub hub, string sessionKey, byte[] deviceId, byte[] deviceKey, int chunkSize = 181)
    {
        _hub = hub;
        SessionKey = sessionKey;
        _deviceId = deviceId;
        _deviceKey = deviceKey;
        Transport = new FakeTransport(chunkSize);
    }

    public string SessionKey { get; }

    public FakeTransport Transport { get; }

    public async Task ConnectAsync()
    {
        var nonceI = SecureRandomSource.Instance.Next(16);
        await SendPlainAsync(PlainMessages.Hello(_deviceId, nonceI));
        var challenge = NextPlain();
        Assert.Equal((byte)MessageType.Challenge, challenge[0]);
        var nonceP = challenge[1..];
        await SendPlainAsync(PlainMessages.Auth(ProtocolCrypto.AuthMac(_deviceKey, _deviceId, nonceI, nonceP)));
        var welcome = NextPlain();
        Assert.Equal((byte)MessageType.Welcome, welcome[0]);
        Assert.Equal(ProtocolCrypto.WelcomeMac(_deviceKey, _deviceId, nonceI, nonceP), welcome[1..]);
        _channel = SealedChannel.ForIphone(ProtocolCrypto.DeriveSessionKeys(_deviceKey, nonceI, nonceP));
    }

    public async Task SendPlainAsync(byte[] message)
    {
        foreach (var fragment in Fragmenter.Split(message, Transport.ChunkSize))
        {
            await _hub.ReceiveAsync(SessionKey, Transport, fragment);
        }
    }

    public Task SendInnerAsync(byte[] inner) => SendPlainAsync(_channel!.Seal(inner));

    public byte[] NextPlain()
    {
        var messages = Transport.Snapshot();
        Assert.True(messages.Count > _consumed, "expected another message from the PC");
        return messages[_consumed++];
    }

    public List<byte[]> DrainInner()
    {
        var result = new List<byte[]>();
        var messages = Transport.Snapshot();
        while (_consumed < messages.Count)
        {
            var message = messages[_consumed++];
            Assert.Equal(OpenStatus.Ok, _channel!.TryOpen(message, out var inner));
            result.Add(inner);
        }
        return result;
    }

    public async Task<List<byte[]>> WaitForInnerAsync(Func<List<byte[]>, bool> done, List<byte[]>? into = null)
    {
        var collected = into ?? [];
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            collected.AddRange(DrainInner());
            if (done(collected))
            {
                return collected;
            }
            await Task.Delay(10);
        }
        throw new TimeoutException("PC did not send the expected messages");
    }

    public void Dispose() => _channel?.Dispose();
}
