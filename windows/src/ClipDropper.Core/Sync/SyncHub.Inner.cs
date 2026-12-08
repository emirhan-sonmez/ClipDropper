using System.Buffers;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Session;

namespace ClipDropper.Core.Sync;

public sealed partial class SyncHub
{
    public Task OnInnerMessageAsync(PeerSession session, InnerType type, ReadOnlyMemory<byte> body)
    {
        var device = session.Device;
        if (device is null)
        {
            return Task.CompletedTask;
        }
        return type switch
        {
            InnerType.Text => HandleTextAsync(device, body),
            InnerType.Offer => HandleRemoteOfferAsync(session, body),
            InnerType.Ping => session.SendInnerAsync(InnerCodec.Empty(InnerType.Pong)),
            InnerType.Ack => HandleAck(body),
            InnerType.BlobStart => HandleBlobStartAsync(session, body),
            InnerType.BlobData => HandleBlobDataAsync(session, body),
            InnerType.BlobEnd => HandleBlobEndAsync(session, device, body),
            InnerType.Pull => HandlePull(session, body),
            InnerType.Cancel => HandleCancelAsync(session, body),
            _ => Task.CompletedTask,
        };
    }

    private async Task HandleTextAsync(DeviceRecord device, ReadOnlyMemory<byte> body)
    {
        var text = InnerCodec.DecodeText(body.Span);
        EchoGuard.RememberIncoming(ClipboardEchoGuard.HashText(text));
        await _host.ApplyTextAsync(text, device).ConfigureAwait(false);
    }

    private Task HandleRemoteOfferAsync(PeerSession session, ReadOnlyMemory<byte> body)
    {
        var offer = InnerCodec.DecodeOffer(body.Span);
        if (offer is null)
        {
            _log.Warn($"Session {session.Key}: malformed OFFER");
            return Task.CompletedTask;
        }
        if (_received.Contains(offer.Id))
        {
            return session.SendInnerAsync(InnerCodec.Reference(InnerType.Ack, offer.Id));
        }
        var reply = offer.Size > ProtocolIds.MaxBleBlobSize ? InnerType.Cancel : InnerType.Pull;
        return session.SendInnerAsync(InnerCodec.Reference(reply, offer.Id));
    }

    private Task HandleAck(ReadOnlyMemory<byte> body)
    {
        var id = InnerCodec.DecodeReference(body.Span);
        if (id is null)
        {
            return Task.CompletedTask;
        }
        _delivered.TryAdd(id, 0);
        var blob = Outgoing.Find(id);
        if (blob is not null)
        {
            OfferDelivered?.Invoke(blob.Offer);
        }
        return Task.CompletedTask;
    }

    private BleBlobReceiver ReceiverFor(PeerSession session) =>
        _receivers.GetOrAdd(session.Key, _ => new BleBlobReceiver(_host.IncomingFolderFor, _time));

    private async Task HandleBlobStartAsync(PeerSession session, ReadOnlyMemory<byte> body)
    {
        var offer = InnerCodec.DecodeOffer(body.Span);
        if (offer is null)
        {
            _log.Warn($"Session {session.Key}: malformed BLOB_START");
            return;
        }
        if (_received.Contains(offer.Id))
        {
            await session.SendInnerAsync(InnerCodec.Reference(InnerType.Ack, offer.Id)).ConfigureAwait(false);
            return;
        }
        var result = await ReceiverFor(session).StartAsync(offer).ConfigureAwait(false);
        if (result != BlobStartResult.Started)
        {
            _log.Warn($"Session {session.Key}: BLOB_START {offer.Id} refused ({result})");
            await session.SendInnerAsync(InnerCodec.Reference(InnerType.Cancel, offer.Id)).ConfigureAwait(false);
            return;
        }
        BeginTrackedReceive(session.Key, offer.Id);
    }

    private async Task HandleBlobDataAsync(PeerSession session, ReadOnlyMemory<byte> body)
    {
        if (!InnerCodec.TryDecodeBlobData(body.Span, out var id, out var offset, out _))
        {
            _log.Warn($"Session {session.Key}: malformed BLOB_DATA");
            return;
        }
        var data = body[InnerCodec.BlobDataHeaderSize..];
        if (!await ReceiverFor(session).AppendAsync(id, offset, data, CancellationToken.None).ConfigureAwait(false))
        {
            EndTrackedReceive(session.Key, id);
            await session.SendInnerAsync(InnerCodec.Reference(InnerType.Cancel, id)).ConfigureAwait(false);
        }
    }

    private async Task HandleBlobEndAsync(PeerSession session, DeviceRecord device, ReadOnlyMemory<byte> body)
    {
        if (!InnerCodec.TryDecodeBlobEnd(body.Span, out var id))
        {
            _log.Warn($"Session {session.Key}: malformed BLOB_END");
            return;
        }
        ReceivedBlob? blob;
        try
        {
            blob = await ReceiverFor(session).FinishAsync(id, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            EndTrackedReceive(session.Key, id);
        }
        if (blob is null)
        {
            _log.Warn($"Session {session.Key}: blob {id} failed verification");
            await session.SendInnerAsync(InnerCodec.Reference(InnerType.Cancel, id)).ConfigureAwait(false);
            return;
        }
        await ApplyReceivedAsync(device, blob).ConfigureAwait(false);
        await session.SendInnerAsync(InnerCodec.Reference(InnerType.Ack, id)).ConfigureAwait(false);
    }

    private async Task ApplyReceivedAsync(DeviceRecord device, ReceivedBlob blob)
    {
        _received.Add(blob.Offer.Id);
        if (blob.Offer.Kind == BlobKinds.Text)
        {
            var text = await File.ReadAllTextAsync(blob.Path).ConfigureAwait(false);
            File.Delete(blob.Path);
            await HandleTextAsync(device, System.Text.Encoding.UTF8.GetBytes(text)).ConfigureAwait(false);
            return;
        }
        await _host.ApplyBlobAsync(blob, device).ConfigureAwait(false);
    }

    private Task HandlePull(PeerSession session, ReadOnlyMemory<byte> body)
    {
        var id = InnerCodec.DecodeReference(body.Span);
        var blob = id is null ? null : Outgoing.Find(id);
        if (id is null || blob is null || blob.Offer.Size > ProtocolIds.MaxBleBlobSize)
        {
            return id is null ? Task.CompletedTask : session.SendInnerAsync(InnerCodec.Reference(InnerType.Cancel, id));
        }
        var key = SendKey(session.Key, id);
        var cancellation = new CancellationTokenSource();
        if (!_bleSends.TryAdd(key, cancellation))
        {
            cancellation.Dispose();
            return Task.CompletedTask;
        }
        _ = Task.Run(() => StreamBlobAsync(session, blob, key, cancellation));
        return Task.CompletedTask;
    }

    private async Task HandleCancelAsync(PeerSession session, ReadOnlyMemory<byte> body)
    {
        var id = InnerCodec.DecodeReference(body.Span);
        if (id is null)
        {
            return;
        }
        if (_bleSends.TryGetValue(SendKey(session.Key, id), out var cancellation))
        {
            cancellation.Cancel();
        }
        if (_receivers.TryGetValue(session.Key, out var receiver) && await receiver.CancelAsync(id).ConfigureAwait(false))
        {
            EndTrackedReceive(session.Key, id);
        }
    }

    private async Task StreamBlobAsync(PeerSession session, OutgoingBlob blob, string key, CancellationTokenSource cancellation)
    {
        using var transfer = BeginTransfer();
        var buffer = ArrayPool<byte>.Shared.Rent(1 + InnerCodec.BlobDataHeaderSize + ProtocolIds.BlobChunkSize);
        try
        {
            await SendBlobFramesAsync(session, blob, buffer, cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.Info($"BLE send of {blob.Offer.Id} cancelled");
        }
        catch (Exception exception)
        {
            _log.Error($"BLE send of {blob.Offer.Id} failed", exception);
            await session.SendInnerAsync(InnerCodec.Reference(InnerType.Cancel, blob.Offer.Id)).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            _bleSends.TryRemove(key, out _);
            cancellation.Dispose();
        }
    }

    private static async Task SendBlobFramesAsync(PeerSession session, OutgoingBlob blob, byte[] buffer, CancellationToken cancellationToken)
    {
        var offer = blob.Offer;
        var idBytes = Convert.FromHexString(offer.Id);
        await using var file = OutgoingBlobStore.OpenForRead(blob.Path);
        if (file.Length != offer.Size)
        {
            throw new IOException($"Blob {offer.Id} changed on disk");
        }
        if (!await session.SendInnerAsync(InnerCodec.Offer(InnerType.BlobStart, offer), cancellationToken).ConfigureAwait(false))
        {
            return;
        }
        var dataStart = 1 + InnerCodec.BlobDataHeaderSize;
        long offset = 0;
        while (offset < offer.Size)
        {
            var wanted = (int)Math.Min(ProtocolIds.BlobChunkSize, offer.Size - offset);
            var read = await file.ReadAtLeastAsync(buffer.AsMemory(dataStart, wanted), wanted, throwOnEndOfStream: true, cancellationToken).ConfigureAwait(false);
            var length = InnerCodec.WriteBlobData(buffer, idBytes, offset, read);
            if (!await session.SendInnerAsync(buffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false))
            {
                return;
            }
            offset += read;
        }
        await session.SendInnerAsync(InnerCodec.BlobEnd(offer.Id), cancellationToken).ConfigureAwait(false);
    }

    private static string SendKey(string sessionKey, string id) => sessionKey + "|" + id;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IDisposable> _receiveScopes = new(StringComparer.Ordinal);

    private void BeginTrackedReceive(string sessionKey, string id)
    {
        var scope = BeginTransfer();
        if (!_receiveScopes.TryAdd(SendKey(sessionKey, id), scope))
        {
            scope.Dispose();
        }
    }

    private void EndTrackedReceive(string sessionKey, string id)
    {
        if (_receiveScopes.TryRemove(SendKey(sessionKey, id), out var scope))
        {
            scope.Dispose();
        }
    }
}
