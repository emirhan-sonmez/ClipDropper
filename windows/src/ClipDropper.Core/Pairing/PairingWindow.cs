using System.Security.Cryptography;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Protocol;
using static ClipDropper.Core.Protocol.ProtocolIds;

namespace ClipDropper.Core.Pairing;

public sealed record PairingTicket(byte[] Secret, DateTimeOffset ExpiresAt);

public sealed record PairOutcome(byte[] Response, DeviceRecord? Device)
{
    public bool Succeeded => Device is not null;
}

public sealed class PairingWindow
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(120);
    public const int MaxFailures = 5;
    private const string FallbackDeviceName = "iPhone";

    private readonly Lock _gate = new();
    private readonly byte[] _pcId;
    private readonly IDeviceStore _devices;
    private readonly TimeProvider _time;
    private readonly IRandomSource _random;
    private byte[]? _secret;
    private DateTimeOffset _expiresAt;
    private int _failures;
    private bool _lockedOut;

    public PairingWindow(byte[] pcId, IDeviceStore devices, TimeProvider time, IRandomSource random)
    {
        _pcId = pcId;
        _devices = devices;
        _time = time;
        _random = random;
    }

    public event Action<DeviceRecord>? DevicePaired;

    public event Action? Closed;

    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return _secret is not null && _time.GetUtcNow() < _expiresAt;
            }
        }
    }

    public PairingTicket Open()
    {
        lock (_gate)
        {
            ClearSecret();
            _secret = _random.Next(KeySize);
            _expiresAt = _time.GetUtcNow() + Lifetime;
            _failures = 0;
            _lockedOut = false;
            return new PairingTicket((byte[])_secret.Clone(), _expiresAt);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            ClearSecret();
            _lockedOut = false;
        }
        Closed?.Invoke();
    }

    public PairOutcome TryPair(PairMessage message)
    {
        PairOutcome outcome;
        var closed = false;
        lock (_gate)
        {
            outcome = Evaluate(message, ref closed);
        }
        if (outcome.Device is not null)
        {
            _devices.Save(outcome.Device);
            DevicePaired?.Invoke(outcome.Device);
        }
        if (closed)
        {
            Closed?.Invoke();
        }
        return outcome;
    }

    private PairOutcome Evaluate(PairMessage message, ref bool closed)
    {
        if (_lockedOut)
        {
            return Fail(PairFailReason.RateLimited);
        }
        if (_secret is null || _time.GetUtcNow() >= _expiresAt)
        {
            closed = _secret is not null;
            ClearSecret();
            return Fail(PairFailReason.NoActivePairing);
        }
        var expected = ProtocolCrypto.PairProof(_secret, _pcId, message.DeviceId, message.NonceI);
        if (!ProtocolCrypto.MacEquals(expected, message.Proof))
        {
            return RegisterFailure(ref closed);
        }
        var deviceKey = _random.Next(KeySize);
        var nonceP = _random.Next(NonceSize);
        var pairKey = ProtocolCrypto.PairKey(_secret, message.NonceI, nonceP);
        var sealedKey = ProtocolCrypto.SealDeviceKey(pairKey, _pcId, message.DeviceId, deviceKey);
        CryptographicOperations.ZeroMemory(pairKey);
        ClearSecret();
        closed = true;
        var name = string.IsNullOrWhiteSpace(message.DeviceName) ? FallbackDeviceName : message.DeviceName.Trim();
        var device = new DeviceRecord(Hex.Encode(message.DeviceId), name, deviceKey, _time.GetUtcNow());
        return new PairOutcome(PlainMessages.PairOk(nonceP, sealedKey), device);
    }

    private PairOutcome RegisterFailure(ref bool closed)
    {
        _failures++;
        if (_failures < MaxFailures)
        {
            return Fail(PairFailReason.BadProof);
        }
        ClearSecret();
        _lockedOut = true;
        closed = true;
        return Fail(PairFailReason.RateLimited);
    }

    private static PairOutcome Fail(PairFailReason reason) => new(PlainMessages.PairFail(reason), null);

    private void ClearSecret()
    {
        if (_secret is not null)
        {
            CryptographicOperations.ZeroMemory(_secret);
        }
        _secret = null;
    }
}
