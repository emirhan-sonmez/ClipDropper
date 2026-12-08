using System.Net;

namespace ClipDropper.Core.Http;

public sealed class FailedAuthLimiter
{
    public const int MaxFailures = 20;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan BlockDuration = TimeSpan.FromMinutes(5);
    private const int MaxTrackedAddresses = 4096;
    private readonly Lock _gate = new();
    private readonly Dictionary<IPAddress, Entry> _entries = [];
    private readonly TimeProvider _time;

    public FailedAuthLimiter(TimeProvider time) => _time = time;

    public bool IsBlocked(IPAddress address)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            return _entries.TryGetValue(Normalize(address), out var entry) && entry.BlockedUntil > now;
        }
    }

    public void RecordFailure(IPAddress address)
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            var key = Normalize(address);
            if (!_entries.TryGetValue(key, out var entry))
            {
                if (_entries.Count >= MaxTrackedAddresses)
                {
                    Prune(now);
                }
                entry = new Entry();
                _entries[key] = entry;
            }
            while (entry.Failures.Count > 0 && now - entry.Failures.Peek() >= Window)
            {
                entry.Failures.Dequeue();
            }
            entry.Failures.Enqueue(now);
            if (entry.Failures.Count >= MaxFailures)
            {
                entry.BlockedUntil = now + BlockDuration;
                entry.Failures.Clear();
            }
        }
    }

    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private void Prune(DateTimeOffset now)
    {
        var stale = _entries
            .Where(pair => pair.Value.BlockedUntil <= now && (pair.Value.Failures.Count == 0 || now - pair.Value.Failures.Last() >= Window))
            .Select(pair => pair.Key)
            .ToList();
        foreach (var key in stale)
        {
            _entries.Remove(key);
        }
        if (_entries.Count >= MaxTrackedAddresses)
        {
            _entries.Remove(_entries.Keys.First());
        }
    }

    private sealed class Entry
    {
        public Queue<DateTimeOffset> Failures { get; } = new();

        public DateTimeOffset BlockedUntil { get; set; }
    }
}

public sealed class ConnectionLimiter
{
    private readonly Lock _gate = new();
    private readonly Dictionary<IPAddress, int> _perAddress = [];
    private readonly int _maxPerAddress;
    private readonly int _maxTotal;
    private int _total;

    public ConnectionLimiter(int maxPerAddress = 8, int maxTotal = 64)
    {
        _maxPerAddress = maxPerAddress;
        _maxTotal = maxTotal;
    }

    public IDisposable? TryAcquire(IPAddress address)
    {
        lock (_gate)
        {
            var current = _perAddress.GetValueOrDefault(address);
            if (current >= _maxPerAddress || _total >= _maxTotal)
            {
                return null;
            }
            _perAddress[address] = current + 1;
            _total++;
        }
        return new Lease(this, address);
    }

    private void Release(IPAddress address)
    {
        lock (_gate)
        {
            var current = _perAddress.GetValueOrDefault(address) - 1;
            if (current <= 0)
            {
                _perAddress.Remove(address);
            }
            else
            {
                _perAddress[address] = current;
            }
            _total--;
        }
    }

    private sealed class Lease(ConnectionLimiter owner, IPAddress address) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                owner.Release(address);
            }
        }
    }
}
