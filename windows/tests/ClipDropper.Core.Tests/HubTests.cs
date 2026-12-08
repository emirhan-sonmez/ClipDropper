using System.Security.Cryptography;
using System.Text;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Tests;

public sealed class HubTests
{
    [Fact]
    public async Task AuthenticationSendsEndpoint()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        var inner = Assert.Single(iphone.DrainInner());
        Assert.Equal((byte)InnerType.Endpoint, inner[0]);
        var endpoint = InnerCodec.DecodeEndpoint(inner.AsSpan(1));
        Assert.Equal(["192.168.1.20"], endpoint!.Hosts);
        Assert.Equal(51234, endpoint.Port);
        Assert.Single(fixture.Hub.ConnectedDevices);
    }

    [Fact]
    public async Task SmallTextGoesOverBleText()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        Assert.Equal(1, await fixture.Hub.SendTextAsync("Merhaba"));
        var inner = Assert.Single(iphone.DrainInner());
        Assert.Equal(InnerCodec.Text("Merhaba"), inner);
    }

    [Fact]
    public async Task LargeTextIsOffered()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var text = new string('ş', 3000);
        await fixture.Hub.SendTextAsync(text);
        var inner = Assert.Single(iphone.DrainInner());
        Assert.Equal((byte)InnerType.Offer, inner[0]);
        var offer = InnerCodec.DecodeOffer(inner.AsSpan(1))!;
        Assert.Equal(BlobKinds.Text, offer.Kind);
        Assert.Equal(Encoding.UTF8.GetByteCount(text), offer.Size);
        Assert.Equal(B64Url.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(text))), offer.Sha256);
    }

    [Fact]
    public async Task IncomingTextIsAppliedAndNotEchoed()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        await iphone.SendInnerAsync(InnerCodec.Text("from phone"));
        Assert.Equal(["from phone"], fixture.Host.Texts);
        Assert.False(fixture.Hub.EchoGuard.ShouldSend(Core.Sync.ClipboardEchoGuard.HashText("from phone")));
        Assert.True(fixture.Hub.EchoGuard.ShouldSend(Core.Sync.ClipboardEchoGuard.HashText("typed on pc")));
        Assert.False(fixture.Hub.EchoGuard.ShouldSend(Core.Sync.ClipboardEchoGuard.HashText("typed on pc")));
    }

    [Fact]
    public async Task PingIsAnsweredWithPong()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        await iphone.SendInnerAsync(InnerCodec.Empty(InnerType.Ping));
        Assert.Equal(InnerCodec.Empty(InnerType.Pong), Assert.Single(iphone.DrainInner()));
    }

    [Fact]
    public async Task PendingTextIsFlushedWhenDeviceConnects()
    {
        await using var fixture = new HubFixture();
        Assert.Equal(0, await fixture.Hub.SendTextAsync("queued"));
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        var inner = iphone.DrainInner();
        Assert.Equal(2, inner.Count);
        Assert.Equal(InnerCodec.Text("queued"), inner[1]);
    }

    [Fact]
    public async Task IphoneToPcBlobRoundTripOverBle()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone("session-a", 244);
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var payload = RandomNumberGenerator.GetBytes(3 * ProtocolIds.BlobChunkSize + 123);
        var offer = new Offer(BlobIds.New(), BlobKinds.File, "report.pdf", "application/pdf", payload.Length, B64Url.Encode(SHA256.HashData(payload)));
        await iphone.SendInnerAsync(InnerCodec.Offer(InnerType.BlobStart, offer));
        var idBytes = Convert.FromHexString(offer.Id);
        for (var offset = 0; offset < payload.Length; offset += ProtocolIds.BlobChunkSize)
        {
            var length = Math.Min(ProtocolIds.BlobChunkSize, payload.Length - offset);
            await iphone.SendInnerAsync(InnerCodec.BlobData(idBytes, offset, payload.AsSpan(offset, length)));
        }
        await iphone.SendInnerAsync(InnerCodec.BlobEnd(offer.Id));
        var blob = Assert.Single(fixture.Host.Blobs);
        Assert.Equal("report.pdf", Path.GetFileName(blob.Path));
        Assert.Equal(payload, await File.ReadAllBytesAsync(blob.Path));
        Assert.Equal(InnerCodec.Reference(InnerType.Ack, offer.Id), Assert.Single(iphone.DrainInner()));
        Assert.False(fixture.Hub.IsBusy);
    }

    [Fact]
    public async Task BleBlobWithWrongHashIsRejectedWithoutLeftovers()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var payload = RandomNumberGenerator.GetBytes(1000);
        var offer = new Offer(BlobIds.New(), BlobKinds.File, "bad.bin", "application/octet-stream", payload.Length, B64Url.Encode(new byte[32]));
        await iphone.SendInnerAsync(InnerCodec.Offer(InnerType.BlobStart, offer));
        await iphone.SendInnerAsync(InnerCodec.BlobData(Convert.FromHexString(offer.Id), 0, payload));
        await iphone.SendInnerAsync(InnerCodec.BlobEnd(offer.Id));
        Assert.Empty(fixture.Host.Blobs);
        Assert.Equal(InnerCodec.Reference(InnerType.Cancel, offer.Id), Assert.Single(iphone.DrainInner()));
        Assert.Empty(Directory.GetFiles(fixture.Host.IncomingFolderFor(BlobKinds.File)));
    }

    [Fact]
    public async Task BleBlobOutOfOrderChunkIsCancelled()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var payload = RandomNumberGenerator.GetBytes(2000);
        var offer = new Offer(BlobIds.New(), BlobKinds.File, "x.bin", "application/octet-stream", payload.Length, B64Url.Encode(SHA256.HashData(payload)));
        await iphone.SendInnerAsync(InnerCodec.Offer(InnerType.BlobStart, offer));
        await iphone.SendInnerAsync(InnerCodec.BlobData(Convert.FromHexString(offer.Id), 1000, payload.AsSpan(1000)));
        Assert.Equal(InnerCodec.Reference(InnerType.Cancel, offer.Id), Assert.Single(iphone.DrainInner()));
        Assert.Empty(Directory.GetFiles(fixture.Host.IncomingFolderFor(BlobKinds.File)));
    }

    [Fact]
    public async Task OversizedBleBlobIsRefused()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var offer = new Offer(BlobIds.New(), BlobKinds.File, "huge.bin", "application/octet-stream", ProtocolIds.MaxBleBlobSize + 1, B64Url.Encode(new byte[32]));
        await iphone.SendInnerAsync(InnerCodec.Offer(InnerType.BlobStart, offer));
        Assert.Equal(InnerCodec.Reference(InnerType.Cancel, offer.Id), Assert.Single(iphone.DrainInner()));
    }

    [Fact]
    public async Task PcToIphoneBlobRoundTripOverBlePull()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone("session-a", 509);
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var payload = RandomNumberGenerator.GetBytes(2 * ProtocolIds.BlobChunkSize + 77);
        var source = Path.Combine(fixture.Temp.Path, "photo.png");
        await File.WriteAllBytesAsync(source, payload);
        var offer = await fixture.Hub.SendFileAsync(source, BlobKinds.Image, "photo.png", "image/png", ownsFile: false);
        var offered = Assert.Single(iphone.DrainInner());
        Assert.Equal(InnerCodec.Offer(InnerType.Offer, offer), offered);

        await iphone.SendInnerAsync(InnerCodec.Reference(InnerType.Pull, offer.Id));
        var frames = await iphone.WaitForInnerAsync(list => list.Count > 0 && list[^1][0] == (byte)InnerType.BlobEnd);

        Assert.Equal((byte)InnerType.BlobStart, frames[0][0]);
        Assert.Equal(offer, InnerCodec.DecodeOffer(frames[0].AsSpan(1)));
        using var received = new MemoryStream();
        foreach (var frame in frames.Skip(1).SkipLast(1))
        {
            Assert.Equal((byte)InnerType.BlobData, frame[0]);
            Assert.True(InnerCodec.TryDecodeBlobData(frame.AsSpan(1), out var id, out var offset, out var data));
            Assert.Equal(offer.Id, id);
            Assert.Equal(received.Length, offset);
            Assert.True(data.Length <= ProtocolIds.BlobChunkSize);
            received.Write(data);
        }
        Assert.Equal(InnerCodec.BlobEnd(offer.Id), frames[^1]);
        Assert.Equal(payload, received.ToArray());
        Assert.Equal(offer.Sha256, B64Url.Encode(SHA256.HashData(received.ToArray())));

        await iphone.SendInnerAsync(InnerCodec.Reference(InnerType.Ack, offer.Id));
        await iphone.WaitForInnerAsync(_ => !fixture.Hub.IsBusy);
    }

    [Fact]
    public async Task PullForUnknownBlobIsCancelled()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var id = BlobIds.New();
        await iphone.SendInnerAsync(InnerCodec.Reference(InnerType.Pull, id));
        Assert.Equal(InnerCodec.Reference(InnerType.Cancel, id), Assert.Single(iphone.DrainInner()));
    }

    [Fact]
    public async Task OutgoingBlobsExpireAfterTenMinutes()
    {
        await using var fixture = new HubFixture();
        var source = Path.Combine(fixture.Temp.Path, "a.txt");
        await File.WriteAllTextAsync(source, "hello");
        var offer = await fixture.Hub.SendFileAsync(source, BlobKinds.File, "a.txt", "text/plain", ownsFile: true);
        fixture.Time.Advance(TimeSpan.FromMinutes(9));
        Assert.NotNull(fixture.Hub.Outgoing.Find(offer.Id));
        fixture.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(fixture.Hub.Outgoing.Find(offer.Id));
        Assert.False(File.Exists(source));
    }

    [Fact]
    public async Task RemovingDeviceClosesItsSession()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        fixture.Devices.Remove(Hex.Encode(fixture.DeviceId));
        Assert.Empty(fixture.Hub.ConnectedDevices);
        Assert.True(iphone.Transport.Disconnected);
    }

    [Fact]
    public async Task NewSessionForSameDeviceReplacesOldOne()
    {
        await using var fixture = new HubFixture();
        using var first = fixture.NewIphone("one");
        using var second = fixture.NewIphone("two");
        await first.ConnectAsync();
        await second.ConnectAsync();
        Assert.True(first.Transport.Disconnected);
        Assert.Single(fixture.Hub.ConnectedDevices);
    }

    [Fact]
    public async Task InterruptedBleTransferClearsBusyAndPartialFile()
    {
        await using var fixture = new HubFixture();
        using var iphone = fixture.NewIphone();
        await iphone.ConnectAsync();
        iphone.DrainInner();
        var payload = RandomNumberGenerator.GetBytes(20_000);
        var offer = new Offer(BlobIds.New(), BlobKinds.File, "partial.bin", "application/octet-stream", payload.Length, B64Url.Encode(SHA256.HashData(payload)));
        await iphone.SendInnerAsync(InnerCodec.Offer(InnerType.BlobStart, offer));
        await iphone.SendInnerAsync(InnerCodec.BlobData(Convert.FromHexString(offer.Id), 0, payload.AsSpan(0, ProtocolIds.BlobChunkSize)));
        Assert.True(fixture.Hub.IsBusy);
        fixture.Hub.Detach(iphone.SessionKey, "link lost");
        await iphone.WaitForInnerAsync(_ => !fixture.Hub.IsBusy && Directory.GetFiles(fixture.Host.IncomingFolderFor(BlobKinds.File)).Length == 0);
        Assert.Empty(fixture.Host.Blobs);
    }
}
