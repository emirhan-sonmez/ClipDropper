using System.Buffers.Binary;
using System.Security.Cryptography;
using ClipDropper.Core.Protocol;
using static ClipDropper.Core.Protocol.ProtocolIds;

namespace ClipDropper.Core.Crypto;

public enum OpenStatus
{
    Ok,
    Malformed,
    ReplayedCounter,
    BadTag,
}

public sealed class SealedChannel : IDisposable
{
    public const int Overhead = 1 + CounterSize + TagSize;
    private const int NonceLength = 12;
    private const int AadLength = 1 + CounterSize;
    private readonly AesGcm _sendAead;
    private readonly AesGcm _receiveAead;
    private ulong _sendCounter;
    private ulong _lastReceivedCounter;

    public SealedChannel(ReadOnlySpan<byte> sendKey, ReadOnlySpan<byte> receiveKey)
    {
        _sendAead = new AesGcm(sendKey, TagSize);
        _receiveAead = new AesGcm(receiveKey, TagSize);
    }

    public static SealedChannel ForPc(SessionKeys keys) => new(keys.PcToIphone, keys.IphoneToPc);

    public static SealedChannel ForIphone(SessionKeys keys) => new(keys.IphoneToPc, keys.PcToIphone);

    public ulong LastSentCounter => _sendCounter;

    public ulong LastReceivedCounter => _lastReceivedCounter;

    public static int SealedLength(int innerLength) => innerLength + Overhead;

    public int Seal(ReadOnlySpan<byte> inner, Span<byte> destination)
    {
        var counter = ++_sendCounter;
        destination[0] = (byte)MessageType.Sealed;
        BinaryPrimitives.WriteUInt64BigEndian(destination[1..], counter);
        Span<byte> nonce = stackalloc byte[NonceLength];
        BuildNonce(counter, nonce);
        var ciphertext = destination.Slice(AadLength, inner.Length);
        var tag = destination.Slice(AadLength + inner.Length, TagSize);
        _sendAead.Encrypt(nonce, inner, ciphertext, tag, destination[..AadLength]);
        return SealedLength(inner.Length);
    }

    public byte[] Seal(ReadOnlySpan<byte> inner)
    {
        var result = new byte[SealedLength(inner.Length)];
        Seal(inner, result);
        return result;
    }

    public OpenStatus TryOpen(ReadOnlySpan<byte> message, out byte[] inner)
    {
        inner = [];
        if (message.Length < Overhead + 1 || message[0] != (byte)MessageType.Sealed)
        {
            return OpenStatus.Malformed;
        }
        var counter = BinaryPrimitives.ReadUInt64BigEndian(message[1..]);
        if (counter <= _lastReceivedCounter)
        {
            return OpenStatus.ReplayedCounter;
        }
        Span<byte> nonce = stackalloc byte[NonceLength];
        BuildNonce(counter, nonce);
        var cipherLength = message.Length - Overhead;
        var plaintext = new byte[cipherLength];
        try
        {
            _receiveAead.Decrypt(nonce, message.Slice(AadLength, cipherLength), message[^TagSize..], plaintext, message[..AadLength]);
        }
        catch (AuthenticationTagMismatchException)
        {
            return OpenStatus.BadTag;
        }
        _lastReceivedCounter = counter;
        inner = plaintext;
        return OpenStatus.Ok;
    }

    public void Dispose()
    {
        _sendAead.Dispose();
        _receiveAead.Dispose();
    }

    private static void BuildNonce(ulong counter, Span<byte> nonce)
    {
        nonce[..4].Clear();
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], counter);
    }
}
