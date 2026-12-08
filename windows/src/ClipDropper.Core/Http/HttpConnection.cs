using System.Buffers;
using System.Net;
using System.Text;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Http;

public sealed class HttpConnection : IDisposable
{
    public const int BufferSize = 64 * 1024;
    private const string BlobPrefix = "/v2/blob/";
    private static ReadOnlySpan<byte> HeadTerminator => "\r\n\r\n"u8;
    private readonly Stream _stream;
    private readonly IPAddress _remote;
    private readonly IHttpBackend _backend;
    private readonly FailedAuthLimiter _limiter;
    private readonly HttpServerOptions _options;
    private readonly ILog _log;
    private readonly CancellationTokenSource _timeout;
    private readonly byte[] _buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
    private int _start;
    private int _end;

    public HttpConnection(Stream stream, IPAddress remote, IHttpBackend backend, FailedAuthLimiter limiter, HttpServerOptions options, ILog log, CancellationToken cancellationToken)
    {
        _stream = stream;
        _remote = remote;
        _backend = backend;
        _limiter = limiter;
        _options = options;
        _log = log;
        _timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    }

    public async Task ServeAsync()
    {
        for (var served = 0; served < _options.MaxRequestsPerConnection; served++)
        {
            var headLength = await ReadHeadAsync().ConfigureAwait(false);
            if (headLength == HeadMissing)
            {
                return;
            }
            if (headLength == HeadTooLarge)
            {
                await WriteSimpleAsync(431, "Request Header Fields Too Large", false).ConfigureAwait(false);
                return;
            }
            var head = HttpRequestHead.Parse(_buffer.AsSpan(_start, headLength));
            _start += headLength + HeadTerminator.Length;
            if (head is null)
            {
                await WriteSimpleAsync(400, "Bad Request", false).ConfigureAwait(false);
                return;
            }
            if (!await HandleAsync(head).ConfigureAwait(false))
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        _timeout.Dispose();
        ArrayPool<byte>.Shared.Return(_buffer);
    }

    private const int HeadMissing = -1;
    private const int HeadTooLarge = -2;

    private async Task<int> ReadHeadAsync()
    {
        var scanned = 0;
        while (true)
        {
            var available = _buffer.AsSpan(_start, _end - _start);
            var searchOffset = Math.Max(0, scanned - (HeadTerminator.Length - 1));
            var index = available[searchOffset..].IndexOf(HeadTerminator);
            if (index >= 0)
            {
                var length = searchOffset + index;
                return length > _options.MaxHeaderBytes ? HeadTooLarge : length;
            }
            if (available.Length >= _options.MaxHeaderBytes + HeadTerminator.Length)
            {
                return HeadTooLarge;
            }
            scanned = available.Length;
            Compact();
            var read = await ReadIntoBufferAsync(_buffer.Length - _end, _options.IdleTimeout).ConfigureAwait(false);
            if (read == 0)
            {
                return HeadMissing;
            }
        }
    }

    private void Compact()
    {
        if (_start == 0)
        {
            return;
        }
        var length = _end - _start;
        _buffer.AsSpan(_start, length).CopyTo(_buffer);
        _start = 0;
        _end = length;
    }

    private async Task<int> ReadIntoBufferAsync(int maxCount, TimeSpan timeout)
    {
        _timeout.CancelAfter(timeout);
        int read;
        try
        {
            read = await _stream.ReadAsync(_buffer.AsMemory(_end, maxCount), _timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (IOException)
        {
            return 0;
        }
        _end += read;
        return read;
    }

    private async Task<bool> HandleAsync(HttpRequestHead head)
    {
        if (_limiter.IsBlocked(_remote))
        {
            await WriteSimpleAsync(429, "Too Many Requests", false, ("Retry-After", "300")).ConfigureAwait(false);
            return false;
        }
        var device = _backend.Authenticate(head.Header("Authorization"));
        if (device is null)
        {
            _limiter.RecordFailure(_remote);
            _log.Warn($"HTTP 401 from {_remote}");
            var canContinue = head.WantsKeepAlive && await TryDrainBodyAsync(head).ConfigureAwait(false);
            await WriteSimpleAsync(401, "Unauthorized", canContinue, ("WWW-Authenticate", "CD2")).ConfigureAwait(false);
            return canContinue;
        }
        if (head.Method == "GET" && head.Path == "/v2/ping")
        {
            return await HandlePingAsync(head).ConfigureAwait(false);
        }
        if (head.Path.StartsWith(BlobPrefix, StringComparison.Ordinal))
        {
            var id = head.Path[BlobPrefix.Length..];
            return head.Method switch
            {
                "GET" => await HandleDownloadAsync(head, id).ConfigureAwait(false),
                "PUT" => await new UploadRequest(this, head, id, device).RunAsync().ConfigureAwait(false),
                _ => await RejectAsync(head, 405, "Method Not Allowed").ConfigureAwait(false),
            };
        }
        return await RejectAsync(head, 404, "Not Found").ConfigureAwait(false);
    }

    private async Task<bool> HandlePingAsync(HttpRequestHead head)
    {
        if (!await TryDrainBodyAsync(head).ConfigureAwait(false))
        {
            await WriteSimpleAsync(400, "Bad Request", false).ConfigureAwait(false);
            return false;
        }
        var body = InnerCodec.PingAnswerJson(_backend.PcIdHex);
        await WriteResponseAsync(200, "OK", head.WantsKeepAlive, body, [("Content-Type", "application/json")]).ConfigureAwait(false);
        return head.WantsKeepAlive;
    }

    private async Task<bool> HandleDownloadAsync(HttpRequestHead head, string id)
    {
        if (!await TryDrainBodyAsync(head).ConfigureAwait(false))
        {
            await WriteSimpleAsync(400, "Bad Request", false).ConfigureAwait(false);
            return false;
        }
        var blob = BlobIds.IsValid(id) ? _backend.FindOutgoing(id) : null;
        FileStream? file = null;
        try
        {
            file = blob is null ? null : OpenMatching(blob);
            if (blob is null || file is null)
            {
                await WriteSimpleAsync(404, "Not Found", head.WantsKeepAlive).ConfigureAwait(false);
                return head.WantsKeepAlive;
            }
            using var transfer = _backend.BeginTransfer();
            var offer = blob.Offer;
            await WriteHeadAsync(200, "OK", offer.Size, head.WantsKeepAlive,
            [
                ("Content-Type", HeaderSafe(offer.Mime)),
                ("X-CD-Kind", offer.Kind),
                ("X-CD-Name", Uri.EscapeDataString(offer.Name)),
                ("X-CD-SHA256", offer.Sha256),
            ]).ConfigureAwait(false);
            return await CopyFileAsync(file, offer.Size).ConfigureAwait(false) && head.WantsKeepAlive;
        }
        finally
        {
            if (file is not null)
            {
                await file.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private FileStream? OpenMatching(OutgoingBlob blob)
    {
        try
        {
            var file = OutgoingBlobStore.OpenForRead(blob.Path);
            if (file.Length == blob.Offer.Size)
            {
                return file;
            }
            file.Dispose();
            _log.Warn($"Outgoing blob {blob.Offer.Id} changed on disk");
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Outgoing blob {blob.Offer.Id} is not readable", exception);
            return null;
        }
    }

    private async Task<bool> CopyFileAsync(FileStream file, long size)
    {
        var remaining = size;
        var chunk = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            while (remaining > 0)
            {
                var read = await file.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, remaining)), _timeout.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    return false;
                }
                _timeout.CancelAfter(_options.ReadTimeout);
                await _stream.WriteAsync(chunk.AsMemory(0, read), _timeout.Token).ConfigureAwait(false);
                remaining -= read;
            }
            await _stream.FlushAsync(_timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
            _log.Warn($"Download to {_remote} aborted", exception);
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    private async Task<bool> RejectAsync(HttpRequestHead head, int status, string reason)
    {
        var canContinue = head.WantsKeepAlive && await TryDrainBodyAsync(head).ConfigureAwait(false);
        await WriteSimpleAsync(status, reason, canContinue).ConfigureAwait(false);
        return canContinue;
    }

    private async Task<bool> TryDrainBodyAsync(HttpRequestHead head)
    {
        if (head.Header("Transfer-Encoding") is not null)
        {
            return false;
        }
        var lengthHeader = head.Header("Content-Length");
        if (lengthHeader is null)
        {
            return true;
        }
        if (!long.TryParse(lengthHeader, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var length) || length > _options.MaxDrainBytes)
        {
            return false;
        }
        return await ReadBodyAsync(length, static (_, _) => ValueTask.CompletedTask).ConfigureAwait(false);
    }

    private async Task<bool> ReadBodyAsync(long length, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> sink)
    {
        var remaining = length;
        var buffered = (int)Math.Min(remaining, _end - _start);
        if (buffered > 0)
        {
            await sink(_buffer.AsMemory(_start, buffered), _timeout.Token).ConfigureAwait(false);
            _start += buffered;
            remaining -= buffered;
        }
        while (remaining > 0)
        {
            _start = 0;
            _end = 0;
            var read = await ReadIntoBufferAsync((int)Math.Min(_buffer.Length, remaining), _options.ReadTimeout).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }
            await sink(_buffer.AsMemory(0, read), _timeout.Token).ConfigureAwait(false);
            _start = read;
            remaining -= read;
        }
        return true;
    }

    private Task WriteSimpleAsync(int status, string reason, bool keepAlive, params (string Name, string Value)[] headers) =>
        WriteResponseAsync(status, reason, keepAlive, [], headers);

    private async Task WriteResponseAsync(int status, string reason, bool keepAlive, byte[] body, (string Name, string Value)[] headers)
    {
        var head = BuildHead(status, reason, body.Length, keepAlive, headers);
        var total = Encoding.ASCII.GetByteCount(head) + body.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            var written = Encoding.ASCII.GetBytes(head, buffer);
            body.CopyTo(buffer, written);
            _timeout.CancelAfter(_options.ReadTimeout);
            await _stream.WriteAsync(buffer.AsMemory(0, total), _timeout.Token).ConfigureAwait(false);
            await _stream.FlushAsync(_timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException)
        {
            _log.Warn($"HTTP response {status} to {_remote} failed", exception);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task WriteHeadAsync(int status, string reason, long contentLength, bool keepAlive, (string Name, string Value)[] headers)
    {
        var bytes = Encoding.ASCII.GetBytes(BuildHead(status, reason, contentLength, keepAlive, headers));
        _timeout.CancelAfter(_options.ReadTimeout);
        await _stream.WriteAsync(bytes, _timeout.Token).ConfigureAwait(false);
    }

    private static string BuildHead(int status, string reason, long contentLength, bool keepAlive, (string Name, string Value)[] headers)
    {
        var builder = new StringBuilder(256);
        builder.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        builder.Append("Content-Length: ").Append(contentLength).Append("\r\n");
        builder.Append("Connection: ").Append(keepAlive ? "keep-alive" : "close").Append("\r\n");
        builder.Append("Cache-Control: no-store\r\n");
        foreach (var (name, value) in headers)
        {
            builder.Append(name).Append(": ").Append(HeaderSafe(value)).Append("\r\n");
        }
        return builder.Append("\r\n").ToString();
    }

    private static string HeaderSafe(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c >= 32 && c < 127)
            {
                builder.Append(c);
            }
        }
        return builder.ToString();
    }

    private sealed class UploadRequest(HttpConnection connection, HttpRequestHead head, string rawId, DeviceRecord device)
    {
        public async Task<bool> RunAsync()
        {
            if (head.Header("Transfer-Encoding") is not null || head.Header("Content-Length") is not { } lengthHeader)
            {
                await connection.WriteSimpleAsync(411, "Length Required", false).ConfigureAwait(false);
                return false;
            }
            if (!long.TryParse(lengthHeader, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var length))
            {
                await connection.WriteSimpleAsync(400, "Bad Request", false).ConfigureAwait(false);
                return false;
            }
            if (length > connection._options.MaxUploadBytes)
            {
                await connection.WriteSimpleAsync(413, "Content Too Large", false).ConfigureAwait(false);
                return false;
            }
            var offer = BuildOffer(length);
            if (offer is null)
            {
                return await connection.RejectAsync(head, 400, "Bad Request").ConfigureAwait(false);
            }
            await SendContinueIfExpectedAsync().ConfigureAwait(false);
            if (connection._backend.WasReceived(offer.Id))
            {
                var drained = await connection.ReadBodyAsync(length, static (_, _) => ValueTask.CompletedTask).ConfigureAwait(false);
                await connection.WriteSimpleAsync(201, "Created", drained && head.WantsKeepAlive).ConfigureAwait(false);
                return drained && head.WantsKeepAlive;
            }
            return await StoreAsync(offer, length).ConfigureAwait(false);
        }

        private Offer? BuildOffer(long length)
        {
            var id = BlobIds.Normalize(rawId);
            head.Query.TryGetValue("kind", out var kind);
            head.Query.TryGetValue("name", out var name);
            head.Query.TryGetValue("sha256", out var sha);
            if (id is null || !BlobKinds.IsValid(kind) || !B64Url.TryDecodeExact(sha, 32, out _))
            {
                return null;
            }
            var mime = head.Header("Content-Type") ?? "application/octet-stream";
            return new Offer(id, kind!, name ?? string.Empty, mime, length, sha!);
        }

        private async Task SendContinueIfExpectedAsync()
        {
            if (head.Header("Expect") is { } expect && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
            {
                await connection._stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), connection._timeout.Token).ConfigureAwait(false);
            }
        }

        private async Task<bool> StoreAsync(Offer offer, long length)
        {
            using var transfer = connection._backend.BeginTransfer();
            ReceivedBlob? received = null;
            var file = IncomingBlobFile.Create(connection._backend.IncomingFolderFor(offer.Kind));
            await using (file.ConfigureAwait(false))
            {
                var complete = await connection.ReadBodyAsync(length, file.WriteAsync).ConfigureAwait(false);
                if (!complete)
                {
                    connection._log.Warn($"Upload {offer.Id} from {connection._remote} ended early");
                    return false;
                }
                var name = BlobNaming.FileNameFor(offer, DateTimeOffset.Now);
                var path = await file.CommitAsync(length, offer.Sha256Bytes, name, connection._timeout.Token).ConfigureAwait(false);
                if (path is not null)
                {
                    received = new ReceivedBlob(offer, path);
                }
            }
            if (received is null)
            {
                connection._log.Warn($"Upload {offer.Id} failed the hash check");
                await connection.WriteSimpleAsync(400, "Bad Request", head.WantsKeepAlive).ConfigureAwait(false);
                return head.WantsKeepAlive;
            }
            await connection._backend.OnBlobReceivedAsync(device, received).ConfigureAwait(false);
            await connection.WriteSimpleAsync(201, "Created", head.WantsKeepAlive).ConfigureAwait(false);
            return head.WantsKeepAlive;
        }
    }
}
