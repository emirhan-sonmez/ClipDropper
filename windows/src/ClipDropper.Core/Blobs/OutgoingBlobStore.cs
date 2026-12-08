using System.Buffers;
using System.Security.Cryptography;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Blobs;

public sealed record OutgoingBlob(Offer Offer, string Path, bool OwnsFile, DateTimeOffset ExpiresAt);

public sealed class OutgoingBlobStore
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private const int HashBufferSize = 128 * 1024;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, OutgoingBlob> _blobs = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly ILog _log;

    public OutgoingBlobStore(TimeProvider time, ILog log)
    {
        _time = time;
        _log = log;
    }

    public static FileStream OpenForRead(string path) => new(path, new FileStreamOptions
    {
        Mode = FileMode.Open,
        Access = FileAccess.Read,
        Share = FileShare.ReadWrite | FileShare.Delete,
        BufferSize = 0,
        Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
    });

    public static async Task<Offer> CreateOfferAsync(string path, string kind, string name, string mime, CancellationToken cancellationToken)
    {
        await using var stream = OpenForRead(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(HashBufferSize);
        long size = 0;
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, HashBufferSize), cancellationToken).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                size += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        return new Offer(BlobIds.New(), kind, name, mime, size, B64Url.Encode(hash.GetHashAndReset()));
    }

    public OutgoingBlob Add(Offer offer, string path, bool ownsFile)
    {
        var blob = new OutgoingBlob(offer, path, ownsFile, _time.GetUtcNow() + Lifetime);
        lock (_gate)
        {
            _blobs[offer.Id] = blob;
        }
        return blob;
    }

    public OutgoingBlob? Find(string id)
    {
        Sweep();
        lock (_gate)
        {
            return _blobs.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<OutgoingBlob> Active()
    {
        Sweep();
        lock (_gate)
        {
            return [.. _blobs.Values.OrderBy(b => b.ExpiresAt)];
        }
    }

    public void Remove(string id)
    {
        OutgoingBlob? removed;
        lock (_gate)
        {
            _blobs.Remove(id, out removed);
        }
        if (removed is not null)
        {
            DeleteIfOwned(removed);
        }
    }

    public void Sweep()
    {
        var now = _time.GetUtcNow();
        List<OutgoingBlob> expired;
        lock (_gate)
        {
            expired = [.. _blobs.Values.Where(b => b.ExpiresAt <= now)];
            foreach (var blob in expired)
            {
                _blobs.Remove(blob.Offer.Id);
            }
        }
        foreach (var blob in expired)
        {
            DeleteIfOwned(blob);
        }
    }

    public void Clear()
    {
        List<OutgoingBlob> all;
        lock (_gate)
        {
            all = [.. _blobs.Values];
            _blobs.Clear();
        }
        foreach (var blob in all)
        {
            DeleteIfOwned(blob);
        }
    }

    private void DeleteIfOwned(OutgoingBlob blob)
    {
        if (!blob.OwnsFile)
        {
            return;
        }
        try
        {
            File.Delete(blob.Path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not delete expired blob file {blob.Path}", exception);
        }
    }
}
