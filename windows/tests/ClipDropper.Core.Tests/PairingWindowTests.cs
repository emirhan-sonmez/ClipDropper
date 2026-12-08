using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Pairing;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Tests;

public sealed class PairingWindowTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly InMemoryDeviceStore _devices = new();
    private readonly byte[] _pcId = SecureRandomSource.Instance.Next(16);
    private readonly PairingWindow _window;

    public PairingWindowTests() => _window = new PairingWindow(_pcId, _devices, _time, SecureRandomSource.Instance);

    [Fact]
    public void ValidProofPairsAndStoresDevice()
    {
        var ticket = _window.Open();
        var outcome = _window.TryPair(PairFor(ticket.Secret));
        Assert.True(outcome.Succeeded);
        Assert.Equal((byte)MessageType.PairOk, outcome.Response[0]);
        Assert.Equal(1 + 16 + 48, outcome.Response.Length);
        Assert.Single(_devices.List());
    }

    [Fact]
    public void SealedKeyOpensOnIphoneSide()
    {
        var ticket = _window.Open();
        var pair = PairFor(ticket.Secret);
        var outcome = _window.TryPair(pair);
        var nonceP = outcome.Response.AsSpan(1, 16);
        var pairKey = ProtocolCrypto.PairKey(ticket.Secret, pair.NonceI, nonceP);
        var key = ProtocolCrypto.OpenDeviceKey(pairKey, _pcId, pair.DeviceId, outcome.Response.AsSpan(17));
        Assert.Equal(outcome.Device!.Key, key);
    }

    [Fact]
    public void WindowExpiresAfter120Seconds()
    {
        var ticket = _window.Open();
        _time.Advance(TimeSpan.FromSeconds(119));
        Assert.True(_window.IsOpen);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_window.IsOpen);
        var outcome = _window.TryPair(PairFor(ticket.Secret));
        Assert.Equal(PlainMessages.PairFail(PairFailReason.NoActivePairing), outcome.Response);
        Assert.Empty(_devices.List());
    }

    [Fact]
    public void SecretIsSingleUse()
    {
        var ticket = _window.Open();
        Assert.True(_window.TryPair(PairFor(ticket.Secret)).Succeeded);
        var second = _window.TryPair(PairFor(ticket.Secret));
        Assert.Equal(PlainMessages.PairFail(PairFailReason.NoActivePairing), second.Response);
        Assert.Single(_devices.List());
    }

    [Fact]
    public void FiveFailuresLockTheWindow()
    {
        var ticket = _window.Open();
        var wrongSecret = SecureRandomSource.Instance.Next(32);
        for (var i = 1; i < PairingWindow.MaxFailures; i++)
        {
            Assert.Equal(PlainMessages.PairFail(PairFailReason.BadProof), _window.TryPair(PairFor(wrongSecret)).Response);
        }
        Assert.Equal(PlainMessages.PairFail(PairFailReason.RateLimited), _window.TryPair(PairFor(wrongSecret)).Response);
        Assert.False(_window.IsOpen);
        Assert.Equal(PlainMessages.PairFail(PairFailReason.RateLimited), _window.TryPair(PairFor(ticket.Secret)).Response);
        Assert.Empty(_devices.List());
    }

    [Fact]
    public void ReopeningResetsFailures()
    {
        _window.Open();
        var wrongSecret = SecureRandomSource.Instance.Next(32);
        for (var i = 0; i < PairingWindow.MaxFailures; i++)
        {
            _window.TryPair(PairFor(wrongSecret));
        }
        var ticket = _window.Open();
        Assert.True(_window.TryPair(PairFor(ticket.Secret)).Succeeded);
    }

    [Fact]
    public void CancelClosesWindow()
    {
        var ticket = _window.Open();
        _window.Cancel();
        Assert.Equal(PlainMessages.PairFail(PairFailReason.NoActivePairing), _window.TryPair(PairFor(ticket.Secret)).Response);
    }

    [Fact]
    public void QrUriCarriesSecretAndFingerprint()
    {
        var ticket = _window.Open();
        var fingerprint = SecureRandomSource.Instance.Next(32);
        var uri = PairingUri.Build(_pcId, "Desk PC & Co", ticket.Secret, fingerprint);
        Assert.StartsWith("clipdropper://pair?v=2&pc=" + Hex.Encode(_pcId) + "&n=Desk%20PC%20%26%20Co&s=", uri);
        Assert.EndsWith("&fp=" + B64Url.Encode(fingerprint), uri);
    }

    private PairMessage PairFor(byte[] secret)
    {
        var deviceId = SecureRandomSource.Instance.Next(16);
        var nonceI = SecureRandomSource.Instance.Next(16);
        return new PairMessage(deviceId, nonceI, ProtocolCrypto.PairProof(secret, _pcId, deviceId, nonceI), "Test iPhone");
    }
}
