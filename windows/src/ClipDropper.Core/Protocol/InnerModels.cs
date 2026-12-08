using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipDropper.Core.Protocol;

public static class BlobKinds
{
    public const string Text = "text";
    public const string Image = "image";
    public const string File = "file";

    public static bool IsValid(string? kind) => kind is Text or Image or File;
}

public sealed record Offer(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("mime")] string Mime,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256)
{
    [JsonIgnore]
    public byte[] Sha256Bytes => B64Url.TryDecodeExact(Sha256, 32, out var bytes) ? bytes : [];
}

public sealed record EndpointInfo(
    [property: JsonPropertyName("hosts")] IReadOnlyList<string> Hosts,
    [property: JsonPropertyName("port")] int Port);

public sealed record BlobReference([property: JsonPropertyName("id")] string Id);

public sealed record PcInfo(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("pc")] string PcId,
    [property: JsonPropertyName("n")] string Name);

public sealed record PingAnswer([property: JsonPropertyName("pc")] string PcId);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(Offer))]
[JsonSerializable(typeof(EndpointInfo))]
[JsonSerializable(typeof(BlobReference))]
[JsonSerializable(typeof(PcInfo))]
[JsonSerializable(typeof(PingAnswer))]
internal sealed partial class ProtocolJsonContext : JsonSerializerContext
{
    private static ProtocolJsonContext? _wire;

    public static ProtocolJsonContext Wire => _wire ??= new ProtocolJsonContext(new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = false,
    });
}
