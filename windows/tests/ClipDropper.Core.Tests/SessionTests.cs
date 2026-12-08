using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Pairing;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Session;

namespace ClipDropper.Core.Tests;

public sealed class SessionTests
{
    private static readonly byte[] PcId = Vectors.Input("pcId");
    private static readonly byte[] DeviceId = Vectors.Input("deviceId");
    private static readonly byte[] DeviceKey = Vectors.Input("deviceKey");
    private static readonly byte[] NonceI = Vectors.Input("nonceI");
    private static readonly byte[] NonceP = Vectors.Input("nonceP");

    private sealed class RecordingHandler : ISessionHandler
    {
        public List<(InnerType Type, byte[] Body)> Inner { get; } = [];

        public int Authenticated { get; private set; }

        public string? ClosedReason { get; private set; }

        public Task OnAuthenticatedAsync(PeerSession session)
        {
            Authenticated++;
            return Task.CompletedTask;
        }

        public Task OnInnerMessageAsync(PeerSession session, InnerType type, ReadOnlyMemory<byte> body)
        {
            Inner.Add((type, body.ToArray()));
            return Task.CompletedTask;
        }

        public void OnClosed(PeerSession session, string reason) => ClosedReason = reason;
    }

    private sealed class Rig
    {
        public Rig(bool knownDevice = true, IRandomSource? random = null)
        {
            Random = random ?? new QueueRandom(NonceP);
            if (knownDevice)
            {
                Devices.Save(new DeviceRecord(Hex.Encode(DeviceId), "iPhone", DeviceKey, DateTimeOffset.UnixEpoch));
            }
            Pairing = new PairingWindow(PcId, Devices, Time, Random);
        }

        public ManualTimeProvider Time { get; } = new();

        public InMemoryDeviceStore Devices { get; } = new();

        public IRandomSource Random { get; }

        public PairingWindow Pairing { get; }

        public PeerSession NewSession(string key, FakeTransport transport, RecordingHandler handler) =>
            new(key, transport, Devices, Pairing, Random, handler, NullLog.Instance);
    }

    [Fact]
    public async Task HandshakeReproducesVectorMessages()
    {
        var rig = new Rig();
        var transport = new FakeTransport();
        var handler = new RecordingHandler();
        var session = rig.NewSession("a", transport, handler);

        await Fragments.DeliverAsync(session, Vectors.Bytes("auth", "helloMessage"));
        Assert.Equal(Vectors.Bytes("auth", "challengeMessage"), transport.Last);

        await Fragments.DeliverAsync(session, PlainMessages.Auth(Vectors.Bytes("auth", "auth")));
        Assert.Equal(PlainMessages.Welcome(Vectors.Bytes("auth", "welcome")), transport.Last);
        Assert.True(session.IsAuthenticated);
        Assert.Equal(1, handler.Authenticated);

        await Fragments.DeliverAsync(session, Convert.FromHexString(SealedField(0, "message")));
        var (type, body) = Assert.Single(handler.Inner);
        Assert.Equal(InnerType.Text, type);
        Assert.Equal(Convert.FromHexString(SealedField(0, "inner"))[1..], body);

        Assert.True(await session.SendInnerAsync(Convert.FromHexString(SealedField(1, "inner"))));
        Assert.Equal(Convert.FromHexString(SealedField(1, "message")), transport.Last);
        Assert.True(await session.SendInnerAsync(Convert.FromHexString(SealedField(2, "inner"))));
        Assert.Equal(Convert.FromHexString(SealedField(2, "message")), transport.Last);
    }

    [Fact]
    public async Task OutgoingSealedMessagesUseChunk181Fragments()
    {
        var rig = new Rig();
        var transport = new FakeTransport(181);
        var session = rig.NewSession("a", transport, new RecordingHandler());
        await AuthenticateWithVectorsAsync(session);
        transport.Fragments.Clear();
        await session.SendInnerAsync(Convert.FromHexString(SealedField(1, "inner")));
        Assert.All(transport.Fragments, f => Assert.True(f.Length <= 182));
        Assert.Equal(Convert.FromHexString(SealedField(1, "message")), transport.Last);
    }

    [Fact]
    public async Task PairThenAuthenticateOnSameSession()
    {
        var random = new QueueRandom(Vectors.Input("pairSecret"), DeviceKey, NonceP, NonceP);
        var rig = new Rig(knownDevice: false, random);
        var ticket = rig.Pairing.Open();
        Assert.Equal(Vectors.Input("pairSecret"), ticket.Secret);
        var transport = new FakeTransport();
        var handler = new RecordingHandler();
        var session = rig.NewSession("a", transport, handler);

        await Fragments.DeliverAsync(session, Vectors.Bytes("auth", "helloMessage"));
        Assert.Equal(PlainMessages.UnknownDevice(), transport.Last);

        await Fragments.DeliverAsync(session, Vectors.Bytes("pair", "pairMessage"));
        Assert.Equal(Vectors.Bytes("pair", "pairOkMessage"), transport.Last);
        var stored = rig.Devices.Find(Hex.Encode(DeviceId));
        Assert.NotNull(stored);
        Assert.Equal(DeviceKey, stored.Key);
        Assert.Equal("Emir's iPhone", stored.Name);
        Assert.False(rig.Pairing.IsOpen);

        await AuthenticateWithVectorsAsync(session);
        Assert.True(session.IsAuthenticated);
    }

    [Fact]
    public async Task UnknownDeviceGetsUnknownDevice()
    {
        var rig = new Rig(knownDevice: false);
        var transport = new FakeTransport();
        var session = rig.NewSession("a", transport, new RecordingHandler());
        await Fragments.DeliverAsync(session, PlainMessages.Hello(SecureRandomSource.Instance.Next(16), NonceI));
        Assert.Equal(new byte[] { (byte)MessageType.UnknownDevice }, transport.Last);
        Assert.False(session.IsAuthenticated);
        Assert.NotEqual(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task WrongAuthIsDeniedAndDisconnects()
    {
        var rig = new Rig();
        var transport = new FakeTransport();
        var handler = new RecordingHandler();
        var session = rig.NewSession("a", transport, handler);
        await Fragments.DeliverAsync(session, Vectors.Bytes("auth", "helloMessage"));
        var wrong = Vectors.Bytes("auth", "auth");
        wrong[0] ^= 0x01;
        await Fragments.DeliverAsync(session, PlainMessages.Auth(wrong));
        Assert.Equal(PlainMessages.Denied(), transport.Last);
        Assert.Equal(SessionState.Closed, session.State);
        Assert.True(transport.Disconnected);
        Assert.Equal(0, handler.Authenticated);
    }

    [Fact]
    public async Task AuthWithoutChallengeIsDenied()
    {
        var rig = new Rig();
        var transport = new FakeTransport();
        var session = rig.NewSession("a", transport, new RecordingHandler());
        await Fragments.DeliverAsync(session, PlainMessages.Auth(Vectors.Bytes("auth", "auth")));
        Assert.Equal(PlainMessages.Denied(), transport.Last);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task ReplayedCounterIsRejected()
    {
        var (session, transport, handler) = await AuthenticatedAsync();
        var message = Convert.FromHexString(SealedField(0, "message"));
        await Fragments.DeliverAsync(session, message);
        Assert.Single(handler.Inner);
        await Fragments.DeliverAsync(session, message);
        Assert.Single(handler.Inner);
        Assert.Equal(SessionState.Closed, session.State);
        Assert.True(transport.Disconnected);
    }

    [Fact]
    public async Task NonIncreasingCounterIsRejected()
    {
        var (session, _, handler) = await AuthenticatedAsync();
        var keys = ProtocolCrypto.DeriveSessionKeys(DeviceKey, NonceI, NonceP);
        using var iphone = SealedChannel.ForIphone(keys);
        iphone.Seal([0x04]);
        iphone.Seal([0x04]);
        var third = iphone.Seal([0x04]);
        using var other = SealedChannel.ForIphone(keys);
        var second = other.Seal([0x04]);
        second = other.Seal([0x04]);
        await Fragments.DeliverAsync(session, third);
        Assert.Single(handler.Inner);
        await Fragments.DeliverAsync(session, second);
        Assert.Single(handler.Inner);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task TamperedTagIsRejected()
    {
        var (session, _, handler) = await AuthenticatedAsync();
        var message = Convert.FromHexString(SealedField(0, "message"));
        message[^1] ^= 0x80;
        await Fragments.DeliverAsync(session, message);
        Assert.Empty(handler.Inner);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task TamperedCounterIsRejected()
    {
        var (session, _, handler) = await AuthenticatedAsync();
        var message = Convert.FromHexString(SealedField(0, "message"));
        message[8] = 0x05;
        await Fragments.DeliverAsync(session, message);
        Assert.Empty(handler.Inner);
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task PlaintextAfterWelcomeIsProtocolError()
    {
        var (session, _, _) = await AuthenticatedAsync();
        await Fragments.DeliverAsync(session, Vectors.Bytes("auth", "helloMessage"));
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task SealedBeforeWelcomeIsIgnored()
    {
        var rig = new Rig();
        var transport = new FakeTransport();
        var handler = new RecordingHandler();
        var session = rig.NewSession("a", transport, handler);
        await Fragments.DeliverAsync(session, Convert.FromHexString(SealedField(0, "message")));
        Assert.Empty(handler.Inner);
        Assert.Empty(transport.Messages);
        Assert.Equal(SessionState.AwaitingHello, session.State);
    }

    [Fact]
    public async Task AuthorizationIsPerSession()
    {
        var rig = new Rig(random: new QueueRandom(NonceP));
        var transportA = new FakeTransport();
        var transportB = new FakeTransport();
        var handlerA = new RecordingHandler();
        var handlerB = new RecordingHandler();
        var sessionA = rig.NewSession("A", transportA, handlerA);
        var sessionB = rig.NewSession("B", transportB, handlerB);
        await AuthenticateWithVectorsAsync(sessionA);
        Assert.True(sessionA.IsAuthenticated);
        Assert.False(sessionB.IsAuthenticated);
        await Fragments.DeliverAsync(sessionB, Convert.FromHexString(SealedField(0, "message")));
        Assert.Empty(handlerB.Inner);
        Assert.Empty(transportB.Messages);
        Assert.False(await sessionB.SendInnerAsync(new byte[] { 0x04 }));
        await Fragments.DeliverAsync(sessionB, PlainMessages.Auth(Vectors.Bytes("auth", "auth")));
        Assert.Equal(PlainMessages.Denied(), transportB.Last);
        Assert.True(sessionA.IsAuthenticated);
    }

    [Fact]
    public async Task InvalidFragmentFlagClosesSession()
    {
        var rig = new Rig();
        var session = rig.NewSession("a", new FakeTransport(), new RecordingHandler());
        await session.ReceiveFragmentAsync(new byte[] { 0x02, 0x01 });
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task OversizedMessageClosesSession()
    {
        var rig = new Rig();
        var session = rig.NewSession("a", new FakeTransport(), new RecordingHandler());
        var chunk = new byte[513];
        chunk[0] = Fragmenter.MoreFlag;
        for (var i = 0; i < 129 && session.State != SessionState.Closed; i++)
        {
            await session.ReceiveFragmentAsync(chunk);
        }
        Assert.Equal(SessionState.Closed, session.State);
    }

    [Fact]
    public async Task UnrelatedPlainMessagesAreIgnoredBeforeWelcome()
    {
        var rig = new Rig();
        var transport = new FakeTransport();
        var session = rig.NewSession("a", transport, new RecordingHandler());
        await Fragments.DeliverAsync(session, PlainMessages.Challenge(NonceP));
        Assert.Empty(transport.Messages);
        Assert.Equal(SessionState.AwaitingHello, session.State);
    }

    [Fact]
    public async Task PairWithoutWindowFails()
    {
        var rig = new Rig(knownDevice: false);
        var transport = new FakeTransport();
        var session = rig.NewSession("a", transport, new RecordingHandler());
        await Fragments.DeliverAsync(session, Vectors.Bytes("pair", "pairMessage"));
        Assert.Equal(PlainMessages.PairFail(PairFailReason.NoActivePairing), transport.Last);
    }

    private static async Task<(PeerSession, FakeTransport, RecordingHandler)> AuthenticatedAsync()
    {
        var rig = new Rig();
        var transport = new FakeTransport();
        var handler = new RecordingHandler();
        var session = rig.NewSession("a", transport, handler);
        await AuthenticateWithVectorsAsync(session);
        Assert.True(session.IsAuthenticated);
        return (session, transport, handler);
    }

    private static async Task AuthenticateWithVectorsAsync(PeerSession session)
    {
        await Fragments.DeliverAsync(session, Vectors.Bytes("auth", "helloMessage"));
        await Fragments.DeliverAsync(session, PlainMessages.Auth(Vectors.Bytes("auth", "auth")));
    }

    private static string SealedField(int index, string field) =>
        Vectors.Json.GetProperty("sealed")[index].GetProperty(field).GetString()!;
}
