using ClipDropper.Core.Blobs;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Http;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Sync;

public sealed partial class SyncHub : IHttpBackend
{
    public string PcIdHex => Hex.Encode(_options.PcId);

    public DeviceRecord? Authenticate(string? authorization) => HttpAuthorization.Verify(authorization, _devices);

    public OutgoingBlob? FindOutgoing(string id) => Outgoing.Find(id);

    public string IncomingFolderFor(string kind) => _host.IncomingFolderFor(kind);

    public bool WasReceived(string id) => _received.Contains(id);

    public async Task OnBlobReceivedAsync(DeviceRecord device, ReceivedBlob blob)
    {
        await ApplyReceivedAsync(device, blob).ConfigureAwait(false);
        var ack = InnerCodec.Reference(InnerType.Ack, blob.Offer.Id);
        foreach (var session in _sessions.Values.Where(s => s.IsAuthenticated && s.Device?.Id == device.Id).ToList())
        {
            await session.SendInnerAsync(ack).ConfigureAwait(false);
        }
    }
}
