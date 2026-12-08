using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using ClipDropper.App.Platform;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Sync;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace ClipDropper.App.Ble;

internal enum BleStatus
{
    Starting,
    Advertising,
    Unsupported,
    Off,
    Failed,
}

internal sealed class GattPeripheral : IDisposable
{
    private readonly SyncHub _hub;
    private readonly byte[] _info;
    private readonly ConcurrentDictionary<string, GattLink> _links = new(StringComparer.Ordinal);
    private GattServiceProvider? _provider;
    private GattLocalCharacteristic? _tx;
    private GattLocalCharacteristic? _rx;

    public GattPeripheral(SyncHub hub, byte[] info)
    {
        _hub = hub;
        _info = info;
    }

    public event Action<BleStatus>? StatusChanged;

    public BleStatus Status { get; private set; } = BleStatus.Starting;

    public async Task StartAsync()
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync();
        if (adapter is null)
        {
            SetStatus(BleStatus.Off);
            return;
        }
        if (!adapter.IsPeripheralRoleSupported)
        {
            SetStatus(BleStatus.Unsupported);
            return;
        }
        var created = await GattServiceProvider.CreateAsync(ProtocolIds.Service);
        if (created.Error != BluetoothError.Success)
        {
            AppLog.Instance.Warn($"GATT service could not be created: {created.Error}");
            SetStatus(created.Error == BluetoothError.RadioNotAvailable ? BleStatus.Off : BleStatus.Failed);
            return;
        }
        _provider = created.ServiceProvider;
        await CreateCharacteristicsAsync(_provider.Service);
        _provider.AdvertisementStatusChanged += OnAdvertisementStatusChanged;
        StartAdvertising();
    }

    public void RestartAdvertising()
    {
        if (_provider is null)
        {
            return;
        }
        try
        {
            if (_provider.AdvertisementStatus == GattServiceProviderAdvertisementStatus.Started)
            {
                _provider.StopAdvertising();
            }
            StartAdvertising();
        }
        catch (Exception exception)
        {
            AppLog.Instance.Warn("Restarting BLE advertising failed", exception);
        }
    }

    public void Dispose()
    {
        if (_provider is not null)
        {
            _provider.AdvertisementStatusChanged -= OnAdvertisementStatusChanged;
            if (_provider.AdvertisementStatus == GattServiceProviderAdvertisementStatus.Started)
            {
                _provider.StopAdvertising();
            }
        }
        foreach (var link in _links.Values)
        {
            link.Complete();
        }
    }

    private async Task CreateCharacteristicsAsync(GattLocalService service)
    {
        await CreateAsync(service, ProtocolIds.Info, new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = GattCharacteristicProperties.Read,
            ReadProtectionLevel = GattProtectionLevel.Plain,
            StaticValue = _info.AsBuffer(),
        });
        _rx = await CreateAsync(service, ProtocolIds.Rx, new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = GattCharacteristicProperties.Write | GattCharacteristicProperties.WriteWithoutResponse,
            WriteProtectionLevel = GattProtectionLevel.Plain,
        });
        _tx = await CreateAsync(service, ProtocolIds.Tx, new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = GattCharacteristicProperties.Notify,
            ReadProtectionLevel = GattProtectionLevel.Plain,
            WriteProtectionLevel = GattProtectionLevel.Plain,
        });
        _rx.WriteRequested += OnWriteRequested;
        _tx.SubscribedClientsChanged += OnSubscribedClientsChanged;
    }

    private static async Task<GattLocalCharacteristic> CreateAsync(GattLocalService service, Guid uuid, GattLocalCharacteristicParameters parameters)
    {
        var result = await service.CreateCharacteristicAsync(uuid, parameters);
        if (result.Error != BluetoothError.Success)
        {
            throw new InvalidOperationException($"Characteristic {uuid} could not be created: {result.Error}");
        }
        return result.Characteristic;
    }

    private void StartAdvertising()
    {
        _provider!.StartAdvertising(new GattServiceProviderAdvertisingParameters
        {
            IsConnectable = true,
            IsDiscoverable = true,
        });
    }

    private void OnWriteRequested(GattLocalCharacteristic sender, GattWriteRequestedEventArgs args)
    {
        try
        {
            var session = args.Session;
            var key = session.DeviceId.Id;
            var link = _links.GetOrAdd(key, _ => CreateLink(key, session));
            link.Enqueue(args);
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error("Could not accept a GATT write", exception);
        }
    }

    private GattLink CreateLink(string key, GattSession session)
    {
        session.SessionStatusChanged += OnSessionStatusChanged;
        AppLog.Instance.Info($"BLE link opened: {key}");
        return new GattLink(key, session, _tx!, _hub);
    }

    private void OnSessionStatusChanged(GattSession sender, GattSessionStatusChangedEventArgs args)
    {
        try
        {
            if (args.Status != GattSessionStatus.Closed)
            {
                return;
            }
            sender.SessionStatusChanged -= OnSessionStatusChanged;
            var key = sender.DeviceId.Id;
            if (_links.TryRemove(key, out var link))
            {
                link.Complete();
            }
            _hub.Detach(key, "BLE link closed");
            AppLog.Instance.Info($"BLE link closed: {key}");
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error("Handling a GATT session change failed", exception);
        }
    }

    private void OnSubscribedClientsChanged(GattLocalCharacteristic sender, object args)
    {
        try
        {
            var subscribed = sender.SubscribedClients.Select(c => c.Session.DeviceId.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var (key, link) in _links)
            {
                link.ForgetClient();
                if (!subscribed.Contains(key))
                {
                    _hub.Detach(key, "unsubscribed from notifications");
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error("Handling a subscription change failed", exception);
        }
    }

    private void OnAdvertisementStatusChanged(GattServiceProvider sender, GattServiceProviderAdvertisementStatusChangedEventArgs args)
    {
        try
        {
            AppLog.Instance.Info($"BLE advertisement status: {args.Status} ({args.Error})");
            SetStatus(args.Status switch
            {
                GattServiceProviderAdvertisementStatus.Started or GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData => BleStatus.Advertising,
                GattServiceProviderAdvertisementStatus.Aborted => args.Error == BluetoothError.RadioNotAvailable ? BleStatus.Off : BleStatus.Failed,
                _ => Status,
            });
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error("Handling an advertisement change failed", exception);
        }
    }

    private void SetStatus(BleStatus status)
    {
        if (Status == status)
        {
            return;
        }
        Status = status;
        StatusChanged?.Invoke(status);
    }
}
