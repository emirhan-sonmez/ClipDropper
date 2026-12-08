using System.Security.Cryptography;
using System.Text;

namespace ClipDropper.Core.Sync;

public sealed class ClipboardEchoGuard
{
    private readonly Lock _gate = new();
    private byte[] _lastIncoming = [];
    private byte[] _lastOutgoing = [];

    public static byte[] HashText(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));

    public void RememberIncoming(ReadOnlySpan<byte> hash)
    {
        lock (_gate)
        {
            _lastIncoming = hash.ToArray();
        }
    }

    public bool ShouldSend(ReadOnlySpan<byte> hash)
    {
        lock (_gate)
        {
            if (hash.SequenceEqual(_lastIncoming) || hash.SequenceEqual(_lastOutgoing))
            {
                return false;
            }
            _lastOutgoing = hash.ToArray();
            return true;
        }
    }

    public void Forget()
    {
        lock (_gate)
        {
            _lastIncoming = [];
            _lastOutgoing = [];
        }
    }
}

public sealed class RecentIdSet
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _ids = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private readonly TimeSpan _lifetime;
    private readonly int _capacity;

    public RecentIdSet(TimeProvider time, TimeSpan lifetime, int capacity)
    {
        _time = time;
        _lifetime = lifetime;
        _capacity = capacity;
    }

    public void Add(string id)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_ids.Count >= _capacity)
            {
                Prune(now);
            }
            _ids[id] = now + _lifetime;
        }
    }

    public bool Contains(string id)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            return _ids.TryGetValue(id, out var expiry) && expiry > now;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var expired in _ids.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
        {
            _ids.Remove(expired);
        }
        while (_ids.Count >= _capacity)
        {
            _ids.Remove(_ids.MinBy(pair => pair.Value).Key);
        }
    }
}
