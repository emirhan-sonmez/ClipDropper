using ClipDropper.Core.Blobs;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Diagnostics;
using ClipDropper.Core.Pairing;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Sync;

namespace ClipDropper.Core.Tests;

internal sealed class TestHost : IHubHost
{
    public TestHost(string folder) => Folder = folder;

    public string Folder { get; }

    public List<string> Texts { get; } = [];

    public List<ReceivedBlob> Blobs { get; } = [];

    public EndpointInfo? Endpoint { get; set; } = new(["192.168.1.20"], 51234);

    public string IncomingFolderFor(string kind) => Path.Combine(Folder, kind == BlobKinds.Text ? "text" : "files");

    public EndpointInfo? CurrentEndpoint() => Endpoint;

    public Task ApplyTextAsync(string text, DeviceRecord from)
    {
        lock (Texts)
        {
            Texts.Add(text);
        }
        return Task.CompletedTask;
    }

    public Task ApplyBlobAsync(ReceivedBlob blob, DeviceRecord from)
    {
        lock (Blobs)
        {
            Blobs.Add(blob);
        }
        return Task.CompletedTask;
    }
}

internal sealed class HubFixture : IAsyncDisposable
{
    public HubFixture()
    {
        Temp = new TempDirectory();
        Host = new TestHost(Temp.Path);
        PcId = SecureRandomSource.Instance.Next(16);
        DeviceId = SecureRandomSource.Instance.Next(16);
        DeviceKey = SecureRandomSource.Instance.Next(32);
        Devices.Save(new DeviceRecord(Hex.Encode(DeviceId), "Test iPhone", DeviceKey, Time.GetUtcNow()));
        Pairing = new PairingWindow(PcId, Devices, Time, SecureRandomSource.Instance);
        Hub = new SyncHub(new SyncHubOptions(PcId, Path.Combine(Temp.Path, "out")), Devices, Pairing, Host, Time, SecureRandomSource.Instance, NullLog.Instance);
    }

    public TempDirectory Temp { get; }

    public TestHost Host { get; }

    public ManualTimeProvider Time { get; } = new();

    public InMemoryDeviceStore Devices { get; } = new();

    public PairingWindow Pairing { get; }

    public SyncHub Hub { get; }

    public byte[] PcId { get; }

    public byte[] DeviceId { get; }

    public byte[] DeviceKey { get; }

    public string AuthorizationHeader => ProtocolCrypto.AuthorizationHeader(DeviceKey, DeviceId);

    public SimulatedIphone NewIphone(string sessionKey = "session-a", int chunkSize = 181) =>
        new(Hub, sessionKey, DeviceId, DeviceKey, chunkSize);

    public async ValueTask DisposeAsync()
    {
        await Hub.DisposeAsync();
        Temp.Dispose();
    }
}
