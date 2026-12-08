using System.Globalization;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Protocol;
using Microsoft.Win32;

namespace ClipDropper.App.Platform;

internal sealed class RegistryDeviceStore : IDeviceStore
{
    private const string DevicesKeyPath = AppSettings.RootKeyPath + @"\Devices";
    private readonly Lock _gate = new();
    private Dictionary<string, DeviceRecord> _cache;

    public RegistryDeviceStore() => _cache = LoadAll();

    public event Action? Changed;

    public DeviceRecord? Find(string deviceIdHex)
    {
        lock (_gate)
        {
            return _cache.GetValueOrDefault(deviceIdHex);
        }
    }

    public IReadOnlyList<DeviceRecord> List()
    {
        lock (_gate)
        {
            return [.. _cache.Values.OrderBy(d => d.PairedAt)];
        }
    }

    public void Save(DeviceRecord device)
    {
        lock (_gate)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(DevicesKeyPath + "\\" + device.Id, writable: true))
            {
                key.SetValue("Name", device.Name, RegistryValueKind.String);
                key.SetValue("Key", AppSettings.Protect(device.Key), RegistryValueKind.Binary);
                key.SetValue("PairedAt", device.PairedAt.ToString("O", CultureInfo.InvariantCulture), RegistryValueKind.String);
            }
            _cache = new Dictionary<string, DeviceRecord>(_cache) { [device.Id] = device };
        }
        Changed?.Invoke();
    }

    public bool Remove(string deviceIdHex)
    {
        lock (_gate)
        {
            if (!_cache.ContainsKey(deviceIdHex))
            {
                return false;
            }
            Registry.CurrentUser.DeleteSubKeyTree(DevicesKeyPath + "\\" + deviceIdHex, throwOnMissingSubKey: false);
            var next = new Dictionary<string, DeviceRecord>(_cache);
            next.Remove(deviceIdHex);
            _cache = next;
        }
        Changed?.Invoke();
        return true;
    }

    public bool Rename(string deviceIdHex, string name)
    {
        lock (_gate)
        {
            if (!_cache.TryGetValue(deviceIdHex, out var device))
            {
                return false;
            }
            using (var key = Registry.CurrentUser.CreateSubKey(DevicesKeyPath + "\\" + deviceIdHex, writable: true))
            {
                key.SetValue("Name", name, RegistryValueKind.String);
            }
            _cache = new Dictionary<string, DeviceRecord>(_cache) { [deviceIdHex] = device with { Name = name } };
        }
        Changed?.Invoke();
        return true;
    }

    private static Dictionary<string, DeviceRecord> LoadAll()
    {
        var result = new Dictionary<string, DeviceRecord>(StringComparer.Ordinal);
        using var root = Registry.CurrentUser.OpenSubKey(DevicesKeyPath);
        if (root is null)
        {
            return result;
        }
        foreach (var id in root.GetSubKeyNames())
        {
            var device = Load(root, id);
            if (device is not null)
            {
                result[id] = device;
            }
        }
        return result;
    }

    private static DeviceRecord? Load(RegistryKey root, string id)
    {
        if (!Hex.IsLowerHex(id, ProtocolIds.IdSize))
        {
            return null;
        }
        using var key = root.OpenSubKey(id);
        if (key?.GetValue("Key") is not byte[] protectedKey || AppSettings.Unprotect(protectedKey) is not { Length: ProtocolIds.KeySize } deviceKey)
        {
            AppLog.Instance.Warn($"Ignoring unreadable device entry {id}");
            return null;
        }
        var name = key.GetValue("Name") as string ?? "iPhone";
        var pairedAt = DateTimeOffset.TryParse(key.GetValue("PairedAt") as string, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : DateTimeOffset.UnixEpoch;
        return new DeviceRecord(id, name, deviceKey, pairedAt);
    }
}
