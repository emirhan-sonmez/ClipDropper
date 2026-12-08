using System.Security.Cryptography;

namespace ClipDropper.Core.Blobs;

public sealed class IncomingBlobFile : IAsyncDisposable
{
    private const string TempPrefix = ".clipdropper-";
    private const string TempSuffix = ".part";
    private readonly FileStream _stream;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly string _folder;
    private bool _closed;
    private bool _committed;

    private IncomingBlobFile(string folder, string tempPath, FileStream stream)
    {
        _folder = folder;
        TempPath = tempPath;
        _stream = stream;
    }

    public string TempPath { get; }

    public long Length { get; private set; }

    public static IncomingBlobFile Create(string folder)
    {
        Directory.CreateDirectory(folder);
        var tempPath = Path.Combine(folder, TempPrefix + Guid.NewGuid().ToString("N") + TempSuffix);
        var stream = new FileStream(tempPath, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 0,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        });
        return new IncomingBlobFile(folder, tempPath, stream);
    }

    public static bool IsTempFileName(string fileName) =>
        fileName.StartsWith(TempPrefix, StringComparison.Ordinal) && fileName.EndsWith(TempSuffix, StringComparison.Ordinal);

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        _hash.AppendData(data.Span);
        await _stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        Length += data.Length;
    }

    public async Task<string?> CommitAsync(long expectedSize, ReadOnlyMemory<byte> expectedSha256, string fileName, CancellationToken cancellationToken)
    {
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        await CloseStreamAsync().ConfigureAwait(false);
        Span<byte> actual = stackalloc byte[32];
        _hash.GetHashAndReset(actual);
        if (Length != expectedSize || !CryptographicOperations.FixedTimeEquals(actual, expectedSha256.Span))
        {
            DeleteTemp();
            return null;
        }
        var finalPath = UniqueFile.MoveToUnique(TempPath, _folder, fileName);
        _committed = true;
        return finalPath;
    }

    public async ValueTask DisposeAsync()
    {
        await CloseStreamAsync().ConfigureAwait(false);
        _hash.Dispose();
        if (!_committed)
        {
            DeleteTemp();
        }
    }

    private async ValueTask CloseStreamAsync()
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        await _stream.DisposeAsync().ConfigureAwait(false);
    }

    private void DeleteTemp()
    {
        if (File.Exists(TempPath))
        {
            File.Delete(TempPath);
        }
    }
}
