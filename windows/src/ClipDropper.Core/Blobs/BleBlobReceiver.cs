using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Blobs;

public enum BlobStartResult
{
    Started,
    TooLarge,
    Busy,
}

public sealed class BleBlobReceiver : IAsyncDisposable
{
    public const int MaxConcurrentTransfers = 4;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Transfer> _transfers = new(StringComparer.Ordinal);
    private readonly Func<string, string> _folderForKind;
    private readonly TimeProvider _time;
    private bool _disposed;

    public BleBlobReceiver(Func<string, string> folderForKind, TimeProvider time)
    {
        _folderForKind = folderForKind;
        _time = time;
    }

    public int ActiveCount => _transfers.Count;

    public Task<BlobStartResult> StartAsync(Offer offer) => WithGateAsync(async () =>
    {
        if (_disposed || offer.Size > ProtocolIds.MaxBleBlobSize)
        {
            return BlobStartResult.TooLarge;
        }
        await RemoveAsync(offer.Id).ConfigureAwait(false);
        if (_transfers.Count >= MaxConcurrentTransfers)
        {
            return BlobStartResult.Busy;
        }
        _transfers[offer.Id] = new Transfer(offer, IncomingBlobFile.Create(_folderForKind(offer.Kind)));
        return BlobStartResult.Started;
    });

    public Task<bool> AppendAsync(string id, long offset, ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => WithGateAsync(async () =>
    {
        if (!_transfers.TryGetValue(id, out var transfer))
        {
            return false;
        }
        var valid = data.Length is > 0 and <= ProtocolIds.BlobChunkSize
            && offset == transfer.File.Length
            && offset + data.Length <= transfer.Offer.Size;
        if (!valid)
        {
            await RemoveAsync(id).ConfigureAwait(false);
            return false;
        }
        await transfer.File.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        return true;
    });

    public Task<ReceivedBlob?> FinishAsync(string id, CancellationToken cancellationToken) => WithGateAsync(async () =>
    {
        if (!_transfers.Remove(id, out var transfer))
        {
            return null;
        }
        await using (transfer.File.ConfigureAwait(false))
        {
            var name = BlobNaming.FileNameFor(transfer.Offer, _time.GetUtcNow());
            var path = await transfer.File.CommitAsync(transfer.Offer.Size, transfer.Offer.Sha256Bytes, name, cancellationToken).ConfigureAwait(false);
            return path is null ? null : new ReceivedBlob(transfer.Offer, path);
        }
    });

    public Task<bool> CancelAsync(string id) => WithGateAsync(() => RemoveAsync(id));

    public async ValueTask DisposeAsync()
    {
        await WithGateAsync(async () =>
        {
            _disposed = true;
            foreach (var transfer in _transfers.Values)
            {
                await transfer.File.DisposeAsync().ConfigureAwait(false);
            }
            _transfers.Clear();
            return true;
        }).ConfigureAwait(false);
    }

    private async Task<bool> RemoveAsync(string id)
    {
        if (!_transfers.Remove(id, out var transfer))
        {
            return false;
        }
        await transfer.File.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    private async Task<T> WithGateAsync<T>(Func<Task<T>> action)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed record Transfer(Offer Offer, IncomingBlobFile File);
}
