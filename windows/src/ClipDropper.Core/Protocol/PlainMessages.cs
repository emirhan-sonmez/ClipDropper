using System.Text;
using static ClipDropper.Core.Protocol.ProtocolIds;

namespace ClipDropper.Core.Protocol;

public sealed record HelloMessage(byte[] DeviceId, byte[] NonceI);

public sealed record PairMessage(byte[] DeviceId, byte[] NonceI, byte[] Proof, string DeviceName);

public static class PlainMessages
{
    private const int HelloLength = 1 + IdSize + NonceSize;
    private const int PairMinimumLength = 1 + IdSize + NonceSize + MacSize;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static byte[] Hello(ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> nonceI) =>
        Compose(MessageType.Hello, deviceId, nonceI);

    public static byte[] Challenge(ReadOnlySpan<byte> nonceP) => Compose(MessageType.Challenge, nonceP);

    public static byte[] UnknownDevice() => [(byte)MessageType.UnknownDevice];

    public static byte[] Auth(ReadOnlySpan<byte> mac) => Compose(MessageType.Auth, mac);

    public static byte[] Welcome(ReadOnlySpan<byte> mac) => Compose(MessageType.Welcome, mac);

    public static byte[] Denied() => [(byte)MessageType.Denied];

    public static byte[] Pair(ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> nonceI, ReadOnlySpan<byte> proof, string deviceName) =>
        Compose(MessageType.Pair, deviceId, nonceI, proof, Encoding.UTF8.GetBytes(deviceName));

    public static byte[] PairOk(ReadOnlySpan<byte> nonceP, ReadOnlySpan<byte> sealedKey) =>
        Compose(MessageType.PairOk, nonceP, sealedKey);

    public static byte[] PairFail(PairFailReason reason) => [(byte)MessageType.PairFail, (byte)reason];

    public static bool TryParseHello(ReadOnlySpan<byte> message, out HelloMessage hello)
    {
        hello = new HelloMessage([], []);
        if (message.Length != HelloLength || message[0] != (byte)MessageType.Hello)
        {
            return false;
        }
        hello = new HelloMessage(message.Slice(1, IdSize).ToArray(), message.Slice(1 + IdSize, NonceSize).ToArray());
        return true;
    }

    public static bool TryParseAuth(ReadOnlySpan<byte> message, out byte[] mac)
    {
        mac = [];
        if (message.Length != 1 + MacSize || message[0] != (byte)MessageType.Auth)
        {
            return false;
        }
        mac = message[1..].ToArray();
        return true;
    }

    public static bool TryParsePair(ReadOnlySpan<byte> message, out PairMessage pair)
    {
        pair = new PairMessage([], [], [], string.Empty);
        if (message.Length < PairMinimumLength || message.Length > PairMinimumLength + MaxNameBytes || message[0] != (byte)MessageType.Pair)
        {
            return false;
        }
        string name;
        try
        {
            name = StrictUtf8.GetString(message[PairMinimumLength..]);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        pair = new PairMessage(
            message.Slice(1, IdSize).ToArray(),
            message.Slice(1 + IdSize, NonceSize).ToArray(),
            message.Slice(1 + IdSize + NonceSize, MacSize).ToArray(),
            name);
        return true;
    }

    private static byte[] Compose(MessageType type, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b = default, ReadOnlySpan<byte> c = default, ReadOnlySpan<byte> d = default)
    {
        var result = new byte[1 + a.Length + b.Length + c.Length + d.Length];
        result[0] = (byte)type;
        var span = result.AsSpan(1);
        a.CopyTo(span);
        span = span[a.Length..];
        b.CopyTo(span);
        span = span[b.Length..];
        c.CopyTo(span);
        span = span[c.Length..];
        d.CopyTo(span);
        return result;
    }
}
