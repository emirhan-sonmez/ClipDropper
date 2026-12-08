using ClipDropper.Core.Blobs;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Http;

public interface IHttpBackend
{
    string PcIdHex { get; }

    DeviceRecord? Authenticate(string? authorization);

    OutgoingBlob? FindOutgoing(string id);

    string IncomingFolderFor(string kind);

    bool WasReceived(string id);

    Task OnBlobReceivedAsync(DeviceRecord device, ReceivedBlob blob);

    IDisposable BeginTransfer();
}

public sealed record HttpServerOptions
{
    public int MaxHeaderBytes { get; init; } = 16 * 1024;

    public long MaxUploadBytes { get; init; } = ProtocolIds.MaxHttpBlobSize;

    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxRequestsPerConnection { get; init; } = 1000;

    public int MaxDrainBytes { get; init; } = 64 * 1024;
}

public static class HttpAuthorization
{
    private const string Scheme = "CD2";

    public static DeviceRecord? Verify(string? header, IDeviceStore devices)
    {
        if (string.IsNullOrEmpty(header) || header.Length > 256)
        {
            return null;
        }
        var parts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || parts[0] != Scheme || !Hex.TryDecodeExact(parts[1].ToLowerInvariant(), ProtocolIds.IdSize, out var deviceId))
        {
            return null;
        }
        if (!B64Url.TryDecodeExact(parts[2], ProtocolIds.MacSize, out var token))
        {
            return null;
        }
        var device = devices.Find(Hex.Encode(deviceId));
        if (device is null)
        {
            return null;
        }
        var expected = ProtocolCrypto.HttpToken(device.Key, deviceId);
        return ProtocolCrypto.MacEquals(expected, token) ? device : null;
    }
}
