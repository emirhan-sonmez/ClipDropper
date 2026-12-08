using System.Buffers.Text;

namespace ClipDropper.Core.Protocol;

public static class Hex
{
    public static string Encode(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(bytes);

    public static byte[] Decode(string hex) => Convert.FromHexString(hex);

    public static bool TryDecodeExact(string? hex, int byteCount, out byte[] bytes)
    {
        bytes = [];
        if (hex is null || hex.Length != byteCount * 2)
        {
            return false;
        }
        var buffer = new byte[byteCount];
        if (Convert.FromHexString(hex, buffer, out _, out var written) != System.Buffers.OperationStatus.Done || written != byteCount)
        {
            return false;
        }
        bytes = buffer;
        return true;
    }

    public static bool IsLowerHex(string? value, int byteCount)
    {
        if (value is null || value.Length != byteCount * 2)
        {
            return false;
        }
        foreach (var c in value)
        {
            if (!char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f'))
            {
                return false;
            }
        }
        return true;
    }
}

public static class B64Url
{
    public static string Encode(ReadOnlySpan<byte> bytes) => Base64Url.EncodeToString(bytes);

    public static bool TryDecodeExact(string? text, int byteCount, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(text) || Base64Url.GetMaxDecodedLength(text.Length) < byteCount)
        {
            return false;
        }
        var buffer = new byte[Base64Url.GetMaxDecodedLength(text.Length)];
        if (!Base64Url.TryDecodeFromChars(text, buffer, out var written) || written != byteCount)
        {
            return false;
        }
        bytes = buffer[..byteCount];
        return true;
    }
}

public static class BlobIds
{
    public static string New() => Hex.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(ProtocolIds.IdSize));

    public static bool IsValid(string? id) => Hex.IsLowerHex(id, ProtocolIds.IdSize);

    public static string? Normalize(string? id)
    {
        if (id is null)
        {
            return null;
        }
        var lower = id.ToLowerInvariant();
        return IsValid(lower) ? lower : null;
    }
}
