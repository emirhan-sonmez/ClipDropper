using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Http;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Tests;

public sealed class HttpTests : IAsyncLifetime
{
    private readonly HubFixture _fixture = new();
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private FailedAuthLimiter _limiter = null!;
    private HttpServerOptions _options = new();
    private Task _acceptLoop = Task.CompletedTask;

    public Task InitializeAsync()
    {
        _limiter = new FailedAuthLimiter(_fixture.Time);
        _listener.Start();
        _acceptLoop = AcceptAsync();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        await _acceptLoop.ContinueWith(_ => { });
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task PingWithKeepAlive()
    {
        using var client = await ConnectAsync();
        for (var i = 0; i < 3; i++)
        {
            await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nHost: pc\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
            var response = await client.ReadResponseAsync();
            Assert.Equal(200, response.Status);
            Assert.Equal("{\"pc\":\"" + Hex.Encode(_fixture.PcId) + "\"}", Encoding.UTF8.GetString(response.Body));
            Assert.Equal("keep-alive", response.Headers["Connection"]);
        }
    }

    [Fact]
    public async Task PipelinedRequestsAreServedInOrder()
    {
        using var client = await ConnectAsync();
        var one = $"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n";
        await client.SendAsync(one + one + $"GET /v2/nothing HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(200, (await client.ReadResponseAsync()).Status);
        Assert.Equal(200, (await client.ReadResponseAsync()).Status);
        Assert.Equal(404, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task MissingOrWrongAuthorizationIs401()
    {
        using var client = await ConnectAsync();
        await client.SendAsync("GET /v2/ping HTTP/1.1\r\n\r\n");
        Assert.Equal(401, (await client.ReadResponseAsync()).Status);
        var wrong = _fixture.AuthorizationHeader[..^4] + "AAAA";
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {wrong}\r\n\r\n");
        Assert.Equal(401, (await client.ReadResponseAsync()).Status);
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: CD2 {Hex.Encode(RandomNumberGenerator.GetBytes(16))} {_fixture.AuthorizationHeader.Split(' ')[2]}\r\n\r\n");
        Assert.Equal(401, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task TwentyFailuresBlockTheAddress()
    {
        using var client = await ConnectAsync();
        for (var i = 0; i < FailedAuthLimiter.MaxFailures; i++)
        {
            await client.SendAsync("GET /v2/ping HTTP/1.1\r\nAuthorization: CD2 00 00\r\n\r\n");
            Assert.Equal(401, (await client.ReadResponseAsync()).Status);
        }
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(429, (await client.ReadResponseAsync()).Status);
        _fixture.Time.Advance(FailedAuthLimiter.BlockDuration);
        using var again = await ConnectAsync();
        await again.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(200, (await again.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task UploadWithoutContentLengthIs411()
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "a.txt", new byte[32])} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(411, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task ChunkedUploadIs411()
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "a.txt", new byte[32])} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n0\r\n\r\n");
        Assert.Equal(411, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task OversizedUploadIs413()
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "a.txt", new byte[32])} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nContent-Length: {ProtocolIds.MaxHttpBlobSize + 1}\r\n\r\n");
        Assert.Equal(413, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task UnauthenticatedUploadIs401AndStoresNothing()
    {
        using var client = await ConnectAsync();
        var body = Encoding.UTF8.GetBytes("secret");
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "a.txt", SHA256.HashData(body))} HTTP/1.1\r\nContent-Length: {body.Length}\r\n\r\n", body);
        Assert.Equal(401, (await client.ReadResponseAsync()).Status);
        Assert.False(Directory.Exists(FilesFolder) && Directory.EnumerateFileSystemEntries(FilesFolder).Any());
    }

    [Fact]
    public async Task HeadersAbove16KbAre431()
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nX-Big: {new string('a', 17 * 1024)}\r\n\r\n");
        Assert.Equal(431, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task HeadersJustBelowLimitAreAccepted()
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nX-Big: {new string('a', 15 * 1024)}\r\n\r\n");
        Assert.Equal(200, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task MalformedRequestLineIs400()
    {
        using var client = await ConnectAsync();
        await client.SendAsync("GARBAGE\r\n\r\n");
        Assert.Equal(400, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task UploadIsStoredWithSanitizedName()
    {
        using var client = await ConnectAsync();
        var body = RandomNumberGenerator.GetBytes(200_000);
        var response = await UploadAsync(client, BlobIds.New(), "..\\..\\Windows\\System32\\evil.dll", body);
        Assert.Equal(201, response.Status);
        var blob = Assert.Single(_fixture.Host.Blobs);
        Assert.Equal(Path.Combine(FilesFolder, "evil.dll"), blob.Path);
        Assert.Equal(body, await File.ReadAllBytesAsync(blob.Path));
        Assert.Single(Directory.GetFiles(FilesFolder));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("NUL.txt", "_NUL.txt")]
    [InlineData("../../../etc/passwd", "passwd")]
    public async Task UploadNamesCannotEscapeOrUseReservedNames(string name, string expected)
    {
        using var client = await ConnectAsync();
        Assert.Equal(201, (await UploadAsync(client, BlobIds.New(), name, [1, 2, 3])).Status);
        Assert.Equal(Path.Combine(FilesFolder, expected), Assert.Single(_fixture.Host.Blobs).Path);
    }

    [Fact]
    public async Task DuplicateNamesGetSuffix()
    {
        using var client = await ConnectAsync();
        Assert.Equal(201, (await UploadAsync(client, BlobIds.New(), "same.txt", Encoding.UTF8.GetBytes("one"))).Status);
        Assert.Equal(201, (await UploadAsync(client, BlobIds.New(), "same.txt", Encoding.UTF8.GetBytes("two"))).Status);
        Assert.Equal("one", await File.ReadAllTextAsync(Path.Combine(FilesFolder, "same.txt")));
        Assert.Equal("two", await File.ReadAllTextAsync(Path.Combine(FilesFolder, "same (2).txt")));
    }

    [Fact]
    public async Task ShaMismatchIs400AndLeavesNoFile()
    {
        using var client = await ConnectAsync();
        var body = RandomNumberGenerator.GetBytes(100_000);
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "x.bin", new byte[32])} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nContent-Length: {body.Length}\r\n\r\n", body);
        Assert.Equal(400, (await client.ReadResponseAsync()).Status);
        Assert.Empty(_fixture.Host.Blobs);
        Assert.Empty(Directory.GetFileSystemEntries(FilesFolder));
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(200, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task TruncatedUploadLeavesNoFile()
    {
        var client = await ConnectAsync();
        var body = RandomNumberGenerator.GetBytes(1000);
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "x.bin", SHA256.HashData(body))} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nContent-Length: 5000\r\n\r\n", body);
        client.Dispose();
        await WaitUntilAsync(() => !Directory.Exists(FilesFolder) || Directory.GetFileSystemEntries(FilesFolder).Length == 0);
        Assert.Empty(_fixture.Host.Blobs);
    }

    [Fact]
    public async Task RepeatedUploadOfSameIdIsAcceptedOnce()
    {
        using var client = await ConnectAsync();
        var id = BlobIds.New();
        Assert.Equal(201, (await UploadAsync(client, id, "once.txt", [9, 9])).Status);
        Assert.Equal(201, (await UploadAsync(client, id, "once.txt", [9, 9])).Status);
        Assert.Single(_fixture.Host.Blobs);
        Assert.Single(Directory.GetFiles(FilesFolder));
    }

    [Fact]
    public async Task ExpectContinueIsHonoured()
    {
        using var client = await ConnectAsync();
        var body = Encoding.UTF8.GetBytes("continue");
        await client.SendAsync($"PUT {UploadPath(BlobIds.New(), "c.txt", SHA256.HashData(body))} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nContent-Length: {body.Length}\r\nExpect: 100-continue\r\n\r\n");
        Assert.Equal(100, (await client.ReadResponseAsync(expectBody: false)).Status);
        await client.SendAsync(string.Empty, body);
        Assert.Equal(201, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task DownloadReturnsBlobWithHeaders()
    {
        var payload = RandomNumberGenerator.GetBytes(300_000);
        var source = Path.Combine(_fixture.Temp.Path, "Ekran görüntüsü.png");
        await File.WriteAllBytesAsync(source, payload);
        var offer = await _fixture.Hub.SendFileAsync(source, BlobKinds.Image, "Ekran görüntüsü.png", "image/png", ownsFile: false);
        using var client = await ConnectAsync();
        await client.SendAsync($"GET /v2/blob/{offer.Id} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        var response = await client.ReadResponseAsync();
        Assert.Equal(200, response.Status);
        Assert.Equal(payload, response.Body);
        Assert.Equal("image/png", response.Headers["Content-Type"]);
        Assert.Equal("image", response.Headers["X-CD-Kind"]);
        Assert.Equal(Uri.EscapeDataString("Ekran görüntüsü.png"), response.Headers["X-CD-Name"]);
        Assert.Equal(offer.Sha256, response.Headers["X-CD-SHA256"]);
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(200, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task DownloadOfUnknownOrExpiredBlobIs404()
    {
        var source = Path.Combine(_fixture.Temp.Path, "e.txt");
        await File.WriteAllTextAsync(source, "soon gone");
        var offer = await _fixture.Hub.SendFileAsync(source, BlobKinds.File, "e.txt", "text/plain", ownsFile: false);
        using var client = await ConnectAsync();
        await client.SendAsync($"GET /v2/blob/{BlobIds.New()} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(404, (await client.ReadResponseAsync()).Status);
        _fixture.Time.Advance(OutgoingBlobStore.Lifetime);
        await client.SendAsync($"GET /v2/blob/{offer.Id} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(404, (await client.ReadResponseAsync()).Status);
    }

    [Theory]
    [InlineData("/v2/blob/../../windows/win.ini")]
    [InlineData("/v2/blob/..%5c..%5cwin.ini")]
    [InlineData("/v2/blob/")]
    [InlineData("/v2/blob/ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ")]
    public async Task TraversalPathsAre404(string path)
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"GET {path} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\n\r\n");
        Assert.Equal(404, (await client.ReadResponseAsync()).Status);
    }

    [Fact]
    public async Task ConnectionCloseIsRespected()
    {
        using var client = await ConnectAsync();
        await client.SendAsync($"GET /v2/ping HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nConnection: close\r\n\r\n");
        var response = await client.ReadResponseAsync();
        Assert.Equal("close", response.Headers["Connection"]);
        Assert.True(await client.IsClosedAsync());
    }

    private string FilesFolder => _fixture.Host.IncomingFolderFor(BlobKinds.File);

    private async Task<HttpTestClient.Response> UploadAsync(HttpTestClient client, string id, string name, byte[] body)
    {
        await client.SendAsync($"PUT {UploadPath(id, name, SHA256.HashData(body))} HTTP/1.1\r\nAuthorization: {_fixture.AuthorizationHeader}\r\nContent-Type: application/octet-stream\r\nContent-Length: {body.Length}\r\n\r\n", body);
        return await client.ReadResponseAsync();
    }

    private static string UploadPath(string id, string name, byte[] sha) =>
        $"/v2/blob/{id}?kind=file&name={Uri.EscapeDataString(name)}&sha256={B64Url.Encode(sha)}";

    private async Task<HttpTestClient> ConnectAsync()
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)_listener.LocalEndpoint).Port);
        return new HttpTestClient(tcp);
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var socket = await _listener.AcceptSocketAsync(_stop.Token);
            socket.NoDelay = true;
            _ = Task.Run(async () =>
            {
                await using var stream = new NetworkStream(socket, ownsSocket: true);
                using var connection = new HttpConnection(stream, ((IPEndPoint)socket.RemoteEndPoint!).Address, _fixture.Hub, _limiter, _options, NullLog.Instance, _stop.Token);
                await connection.ServeAsync();
            });
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "condition not reached");
            await Task.Delay(20);
        }
    }
}

internal sealed class HttpTestClient : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly MemoryStream _pending = new();

    public HttpTestClient(TcpClient tcp)
    {
        _tcp = tcp;
        _stream = tcp.GetStream();
    }

    public sealed record Response(int Status, Dictionary<string, string> Headers, byte[] Body);

    public async Task SendAsync(string head, byte[]? body = null)
    {
        await _stream.WriteAsync(Encoding.UTF8.GetBytes(head));
        if (body is not null)
        {
            await _stream.WriteAsync(body);
        }
    }

    public async Task<Response> ReadResponseAsync(bool expectBody = true)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var headEnd = await FillUntilAsync(() => IndexOfTerminator(), timeout.Token);
        var all = _pending.ToArray();
        var head = Encoding.ASCII.GetString(all, 0, headEnd);
        var lines = head.Split("\r\n");
        var status = int.Parse(lines[0].Split(' ')[1]);
        var headers = lines.Skip(1).Select(l => l.Split(": ", 2)).ToDictionary(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
        var length = expectBody && headers.TryGetValue("Content-Length", out var value) ? int.Parse(value) : 0;
        var bodyStart = headEnd + 4;
        await FillUntilAsync(() => _pending.Length >= bodyStart + length ? 0 : -1, timeout.Token);
        all = _pending.ToArray();
        var body = all.AsSpan(bodyStart, length).ToArray();
        var rest = all.AsSpan(bodyStart + length).ToArray();
        _pending.SetLength(0);
        _pending.Write(rest);
        return new Response(status, headers, body);
    }

    public async Task<bool> IsClosedAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[1];
        try
        {
            return await _stream.ReadAsync(buffer, timeout.Token) == 0;
        }
        catch (IOException)
        {
            return true;
        }
    }

    public void Dispose()
    {
        _stream.Dispose();
        _tcp.Dispose();
    }

    private int IndexOfTerminator() => _pending.ToArray().AsSpan().IndexOf("\r\n\r\n"u8);

    private async Task<int> FillUntilAsync(Func<int> probe, CancellationToken cancellationToken)
    {
        var buffer = new byte[65536];
        while (true)
        {
            var result = probe();
            if (result >= 0)
            {
                return result;
            }
            var read = await _stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                throw new IOException("connection closed before the response was complete");
            }
            _pending.Write(buffer, 0, read);
        }
    }
}
