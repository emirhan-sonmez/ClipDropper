using System.Security.Cryptography;
using ClipDropper.Core.Protocol;
using static ClipDropper.Core.Protocol.ProtocolIds;

namespace ClipDropper.Core.Crypto;

public sealed record SessionKeys(byte[] IphoneToPc, byte[] PcToIphone);

public static class ProtocolCrypto
{
    private static ReadOnlySpan<byte> PairLabel => "CD2-PAIR"u8;
    private static ReadOnlySpan<byte> PairKeyLabel => "CD2-PAIR-KEY"u8;
    private static ReadOnlySpan<byte> PairOkLabel => "CD2-PAIR-OK"u8;
    private static ReadOnlySpan<byte> AuthLabel => "CD2-AUTH"u8;
    private static ReadOnlySpan<byte> WelcomeLabel => "CD2-WELCOME"u8;
    private static ReadOnlySpan<byte> SessionLabel => "CD2-SESSION"u8;
    private static ReadOnlySpan<byte> HttpLabel => "CD2-HTTP"u8;
    private const int PairNonceSize = 12;

    public static byte[] PairProof(ReadOnlySpan<byte> pairSecret, ReadOnlySpan<byte> pcId, ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> nonceI) =>
        Mac(pairSecret, PairLabel, pcId, deviceId, nonceI);

    public static byte[] PairKey(ReadOnlySpan<byte> pairSecret, ReadOnlySpan<byte> nonceI, ReadOnlySpan<byte> nonceP)
    {
        Span<byte> salt = stackalloc byte[nonceI.Length + nonceP.Length];
        nonceI.CopyTo(salt);
        nonceP.CopyTo(salt[nonceI.Length..]);
        var key = new byte[KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, pairSecret, key, salt, PairKeyLabel);
        return key;
    }

    public static byte[] SealDeviceKey(ReadOnlySpan<byte> pairKey, ReadOnlySpan<byte> pcId, ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> deviceKey)
    {
        var result = new byte[deviceKey.Length + TagSize];
        Span<byte> aad = stackalloc byte[PairOkLabel.Length + pcId.Length + deviceId.Length];
        Concat(aad, PairOkLabel, pcId, deviceId);
        using var aead = new AesGcm(pairKey, TagSize);
        aead.Encrypt(stackalloc byte[PairNonceSize], deviceKey, result.AsSpan(0, deviceKey.Length), result.AsSpan(deviceKey.Length), aad);
        return result;
    }

    public static byte[]? OpenDeviceKey(ReadOnlySpan<byte> pairKey, ReadOnlySpan<byte> pcId, ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> sealedKey)
    {
        if (sealedKey.Length != SealedKeySize)
        {
            return null;
        }
        Span<byte> aad = stackalloc byte[PairOkLabel.Length + pcId.Length + deviceId.Length];
        Concat(aad, PairOkLabel, pcId, deviceId);
        var key = new byte[KeySize];
        using var aead = new AesGcm(pairKey, TagSize);
        try
        {
            aead.Decrypt(stackalloc byte[PairNonceSize], sealedKey[..KeySize], sealedKey[KeySize..], key, aad);
            return key;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    public static byte[] AuthMac(ReadOnlySpan<byte> deviceKey, ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> nonceI, ReadOnlySpan<byte> nonceP) =>
        Mac(deviceKey, AuthLabel, deviceId, nonceI, nonceP);

    public static byte[] WelcomeMac(ReadOnlySpan<byte> deviceKey, ReadOnlySpan<byte> deviceId, ReadOnlySpan<byte> nonceI, ReadOnlySpan<byte> nonceP) =>
        Mac(deviceKey, WelcomeLabel, deviceId, nonceI, nonceP);

    public static SessionKeys DeriveSessionKeys(ReadOnlySpan<byte> deviceKey, ReadOnlySpan<byte> nonceI, ReadOnlySpan<byte> nonceP)
    {
        Span<byte> salt = stackalloc byte[nonceI.Length + nonceP.Length];
        nonceI.CopyTo(salt);
        nonceP.CopyTo(salt[nonceI.Length..]);
        Span<byte> okm = stackalloc byte[KeySize * 2];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, deviceKey, okm, salt, SessionLabel);
        var keys = new SessionKeys(okm[..KeySize].ToArray(), okm[KeySize..].ToArray());
        CryptographicOperations.ZeroMemory(okm);
        return keys;
    }

    public static byte[] HttpToken(ReadOnlySpan<byte> deviceKey, ReadOnlySpan<byte> deviceId) =>
        Mac(deviceKey, HttpLabel, deviceId, default, default);

    public static string AuthorizationHeader(ReadOnlySpan<byte> deviceKey, ReadOnlySpan<byte> deviceId) =>
        $"CD2 {Hex.Encode(deviceId)} {B64Url.Encode(HttpToken(deviceKey, deviceId))}";

    public static bool MacEquals(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual) =>
        CryptographicOperations.FixedTimeEquals(expected, actual);

    private static byte[] Mac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> label, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c)
    {
        Span<byte> data = stackalloc byte[label.Length + a.Length + b.Length + c.Length];
        Concat(data, label, a, b, c);
        return HMACSHA256.HashData(key, data);
    }

    private static void Concat(Span<byte> destination, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c, ReadOnlySpan<byte> d = default)
    {
        a.CopyTo(destination);
        b.CopyTo(destination[a.Length..]);
        c.CopyTo(destination[(a.Length + b.Length)..]);
        d.CopyTo(destination[(a.Length + b.Length + c.Length)..]);
    }
}
