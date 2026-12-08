namespace ClipDropper.Core.Devices;

public sealed record DeviceRecord(string Id, string Name, byte[] Key, DateTimeOffset PairedAt);

public interface IDeviceStore
{
    event Action? Changed;

    DeviceRecord? Find(string deviceIdHex);

    IReadOnlyList<DeviceRecord> List();

    void Save(DeviceRecord device);

    bool Remove(string deviceIdHex);

    bool Rename(string deviceIdHex, string name);
}

public sealed class InMemoryDeviceStore : IDeviceStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DeviceRecord> _devices = new(StringComparer.Ordinal);

    public event Action? Changed;

    public DeviceRecord? Find(string deviceIdHex)
    {
        lock (_gate)
        {
            return _devices.GetValueOrDefault(deviceIdHex);
        }
    }

    public IReadOnlyList<DeviceRecord> List()
    {
        lock (_gate)
        {
            return [.. _devices.Values.OrderBy(d => d.PairedAt)];
        }
    }

    public void Save(DeviceRecord device)
    {
        lock (_gate)
        {
            _devices[device.Id] = device;
        }
        Changed?.Invoke();
    }

    public bool Remove(string deviceIdHex)
    {
        bool removed;
        lock (_gate)
        {
            removed = _devices.Remove(deviceIdHex);
        }
        if (removed)
        {
            Changed?.Invoke();
        }
        return removed;
    }

    public bool Rename(string deviceIdHex, string name)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(deviceIdHex, out var device))
            {
                return false;
            }
            _devices[deviceIdHex] = device with { Name = name };
        }
        Changed?.Invoke();
        return true;
    }
}
