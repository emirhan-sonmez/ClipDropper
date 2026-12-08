using ClipDropper.Core.Blobs;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Sync;

public interface IHubHost
{
    string IncomingFolderFor(string kind);

    EndpointInfo? CurrentEndpoint();

    Task ApplyTextAsync(string text, DeviceRecord from);

    Task ApplyBlobAsync(ReceivedBlob blob, DeviceRecord from);
}

public sealed record SyncHubOptions(byte[] PcId, string OutgoingTempFolder)
{
    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(60);
}
