using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ClipDropper.Core.Protocol;

public static class InnerCodec
{
    public const int BlobDataHeaderSize = ProtocolIds.IdSize + 8;

    public static byte[] Text(string text)
    {
        var result = new byte[1 + Encoding.UTF8.GetByteCount(text)];
        result[0] = (byte)InnerType.Text;
        Encoding.UTF8.GetBytes(text, result.AsSpan(1));
        return result;
    }

    public static byte[] Empty(InnerType type) => [(byte)type];

    public static byte[] Offer(InnerType type, Offer offer) => Json(type, offer, ProtocolJsonContext.Wire.Offer);

    public static byte[] Endpoint(EndpointInfo endpoint) => Json(InnerType.Endpoint, endpoint, ProtocolJsonContext.Wire.EndpointInfo);

    public static byte[] Reference(InnerType type, string id) => Json(type, new BlobReference(id), ProtocolJsonContext.Wire.BlobReference);

    public static byte[] BlobEnd(string id)
    {
        var result = new byte[1 + ProtocolIds.IdSize];
        result[0] = (byte)InnerType.BlobEnd;
        Convert.FromHexString(id, result.AsSpan(1), out _, out _);
        return result;
    }

    public static int WriteBlobData(Span<byte> destination, ReadOnlySpan<byte> idBytes, long offset, int dataLength)
    {
        destination[0] = (byte)InnerType.BlobData;
        idBytes.CopyTo(destination[1..]);
        BinaryPrimitives.WriteInt64BigEndian(destination[(1 + ProtocolIds.IdSize)..], offset);
        return 1 + BlobDataHeaderSize + dataLength;
    }

    public static byte[] BlobData(ReadOnlySpan<byte> idBytes, long offset, ReadOnlySpan<byte> data)
    {
        var result = new byte[1 + BlobDataHeaderSize + data.Length];
        WriteBlobData(result, idBytes, offset, data.Length);
        data.CopyTo(result.AsSpan(1 + BlobDataHeaderSize));
        return result;
    }

    public static string DecodeText(ReadOnlySpan<byte> body) => Encoding.UTF8.GetString(body);

    public static Offer? DecodeOffer(ReadOnlySpan<byte> body)
    {
        var offer = TryDeserialize(body, ProtocolJsonContext.Wire.Offer);
        if (offer is null)
        {
            return null;
        }
        var id = BlobIds.Normalize(offer.Id);
        if (id is null || !BlobKinds.IsValid(offer.Kind) || offer.Size < 0 || offer.Sha256Bytes.Length != 32)
        {
            return null;
        }
        var mime = string.IsNullOrWhiteSpace(offer.Mime) ? "application/octet-stream" : offer.Mime;
        return offer with { Id = id, Name = offer.Name ?? string.Empty, Mime = mime };
    }

    public static string? DecodeReference(ReadOnlySpan<byte> body) =>
        BlobIds.Normalize(TryDeserialize(body, ProtocolJsonContext.Wire.BlobReference)?.Id);

    public static EndpointInfo? DecodeEndpoint(ReadOnlySpan<byte> body) =>
        TryDeserialize(body, ProtocolJsonContext.Wire.EndpointInfo);

    public static bool TryDecodeBlobData(ReadOnlySpan<byte> body, out string id, out long offset, out ReadOnlySpan<byte> data)
    {
        id = string.Empty;
        offset = 0;
        data = default;
        if (body.Length < BlobDataHeaderSize)
        {
            return false;
        }
        id = Hex.Encode(body[..ProtocolIds.IdSize]);
        offset = BinaryPrimitives.ReadInt64BigEndian(body[ProtocolIds.IdSize..]);
        data = body[BlobDataHeaderSize..];
        return offset >= 0;
    }

    public static bool TryDecodeBlobEnd(ReadOnlySpan<byte> body, out string id)
    {
        id = body.Length == ProtocolIds.IdSize ? Hex.Encode(body) : string.Empty;
        return id.Length > 0;
    }

    public static byte[] PcInfoJson(PcInfo info) => JsonSerializer.SerializeToUtf8Bytes(info, ProtocolJsonContext.Wire.PcInfo);

    public static byte[] PingAnswerJson(string pcIdHex) => JsonSerializer.SerializeToUtf8Bytes(new PingAnswer(pcIdHex), ProtocolJsonContext.Wire.PingAnswer);

    public static string OfferJson(Offer offer) => JsonSerializer.Serialize(offer, ProtocolJsonContext.Wire.Offer);

    private static byte[] Json<T>(InnerType type, T value, JsonTypeInfo<T> typeInfo)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        var result = new byte[1 + json.Length];
        result[0] = (byte)type;
        json.CopyTo(result, 1);
        return result;
    }

    private static T? TryDeserialize<T>(ReadOnlySpan<byte> body, JsonTypeInfo<T> typeInfo) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(body, typeInfo);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
