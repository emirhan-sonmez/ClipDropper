using System.Text.Json;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Session;

namespace ClipDropper.Core.Tests;

internal static class Vectors
{
    private static readonly Lazy<JsonElement> Root = new(Load);

    public static JsonElement Json => Root.Value;

    public static string FilePath => Locate();

    public static string Str(params string[] path)
    {
        var element = Json;
        foreach (var segment in path)
        {
            element = element.GetProperty(segment);
        }
        return element.GetString()!;
    }

    public static byte[] Bytes(params string[] path) => Convert.FromHexString(Str(path));

    public static byte[] Input(string name) => Bytes("inputs", name);

    private static JsonElement Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Locate()));
        return document.RootElement.Clone();
    }

    private static string Locate()
    {
        var overridePath = Environment.GetEnvironmentVariable("CLIPDROPPER_TEST_VECTORS");
        if (!string.IsNullOrEmpty(overridePath) && File.Exists(overridePath))
        {
            return overridePath;
        }
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "protocol", "test-vectors.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("protocol/test-vectors.json was not found above " + AppContext.BaseDirectory);
    }
}

internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}

internal sealed class QueueRandom : IRandomSource
{
    private readonly Queue<byte[]> _values = new();

    public QueueRandom(params byte[][] values)
    {
        foreach (var value in values)
        {
            _values.Enqueue(value);
        }
    }

    public void Enqueue(byte[] value) => _values.Enqueue(value);

    public void Fill(Span<byte> destination)
    {
        if (_values.Count > 0 && _values.Peek().Length == destination.Length)
        {
            _values.Dequeue().CopyTo(destination);
            return;
        }
        SecureRandomSource.Instance.Fill(destination);
    }
}

internal sealed class FakeTransport : ISessionTransport
{
    private readonly Reassembler _reassembler = new();

    public FakeTransport(int chunkSize = 181) => ChunkSize = chunkSize;

    public int ChunkSize { get; }

    public List<byte[]> Fragments { get; } = [];

    public List<byte[]> Messages { get; } = [];

    public bool Disconnected { get; private set; }

    public ValueTask SendFragmentAsync(ReadOnlyMemory<byte> fragment, CancellationToken cancellationToken)
    {
        lock (Messages)
        {
            Fragments.Add(fragment.ToArray());
            if (_reassembler.Push(fragment.Span, out var message) == ReassemblyStatus.Complete)
            {
                Messages.Add(message);
            }
        }
        return ValueTask.CompletedTask;
    }

    public void Disconnect() => Disconnected = true;

    public byte[] Last
    {
        get
        {
            lock (Messages)
            {
                return Messages[^1];
            }
        }
    }

    public List<byte[]> Snapshot()
    {
        lock (Messages)
        {
            return [.. Messages];
        }
    }
}

internal static class Fragments
{
    public static async Task DeliverAsync(PeerSession session, byte[] message, int chunkSize = 181)
    {
        foreach (var fragment in Fragmenter.Split(message, chunkSize))
        {
            await session.ReceiveFragmentAsync(fragment);
        }
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "clipdropper-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
