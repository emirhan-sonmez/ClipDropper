using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ClipDropper.App.Ble;
using ClipDropper.App.Net;
using ClipDropper.App.Platform;
using ClipDropper.App.Shell;
using ClipDropper.App.UI;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Crypto;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Pairing;
using ClipDropper.Core.Protocol;
using ClipDropper.Core.Sync;
using Microsoft.Win32;

namespace ClipDropper.App;

internal sealed partial class TrayApp : ApplicationContext, IHubHost
{
    private static readonly TimeSpan NetworkSettleDelay = TimeSpan.FromSeconds(2);
    private readonly AppSettings _settings = new();
    private readonly RegistryDeviceStore _devices = new();
    private readonly Control _ui = new();
    private readonly byte[] _pcId;
    private readonly string _pcName;
    private readonly X509Certificate2 _certificate;
    private readonly byte[] _certificateFingerprint;
    private readonly PairingWindow _pairing;
    private readonly SyncHub _hub;
    private readonly TlsServer _tls;
    private readonly GattPeripheral _gatt;
    private readonly NotifyIcon _tray;
    private readonly Toasts _toasts;
    private readonly InstanceChannel _instance = new();
    private readonly System.Threading.Timer _networkDebounce;
    private ClipboardWatcher? _clipboard;
    private IReadOnlyList<string> _lastHosts = [];
    private TrayState _trayState = (TrayState)(-1);

    public TrayApp(StartupCommand command)
    {
        _ = _ui.Handle;
        _pcId = _settings.PcId;
        _pcName = TruncateUtf8(Environment.MachineName, ProtocolIds.MaxNameBytes);
        _certificate = CertificateProvider.LoadOrCreate(_settings, _pcId);
        _certificateFingerprint = CertificateProvider.Fingerprint(_certificate);
        _pairing = new PairingWindow(_pcId, _devices, TimeProvider.System, SecureRandomSource.Instance);
        _hub = new SyncHub(new SyncHubOptions(_pcId, AppPaths.OutgoingTemp), _devices, _pairing, this, TimeProvider.System, SecureRandomSource.Instance, AppLog.Instance);
        _tray = new NotifyIcon { Text = Strings.AppName, Icon = TrayIcons.LoadTray(TrayState.Idle), Visible = true };
        _toasts = new Toasts(_settings, _tray);
        _tls = new TlsServer(_certificate, _hub, TimeProvider.System);
        _gatt = new GattPeripheral(_hub, InnerCodec.PcInfoJson(new PcInfo(ProtocolIds.Version, Hex.Encode(_pcId), _pcName)));
        _networkDebounce = new System.Threading.Timer(_ => OnNetworkSettled(), null, Timeout.Infinite, Timeout.Infinite);
        BuildMenu();
        Start(command);
    }

    public string IncomingFolderFor(string kind) => kind == BlobKinds.Text ? AppPaths.IncomingText : _settings.ReceiveFolder;

    public EndpointInfo? CurrentEndpoint()
    {
        var hosts = NetworkEndpoints.CurrentHosts();
        _lastHosts = hosts;
        return hosts.Count == 0 || _tls.Port == 0 ? null : new EndpointInfo(hosts, _tls.Port);
    }

    public Task ApplyTextAsync(string text, DeviceRecord from) => OnUiAsync(() =>
    {
        ClipboardAccess.SetText(text);
        _clipboard?.IgnoreCurrentContent();
        var preview = Preview(text);
        AddRecent("← " + preview, null);
        _toasts.Show(Strings.TextReceived, preview);
    });

    public Task ApplyBlobAsync(ReceivedBlob blob, DeviceRecord from) => OnUiAsync(() =>
    {
        var name = Path.GetFileName(blob.Path);
        AddRecent("← " + name, blob.Path);
        if (blob.Offer.Kind == BlobKinds.Image && TrySetClipboardImage(blob.Path))
        {
            _toasts.Show(Strings.ImageReceived, name, blob.Path);
            return;
        }
        _toasts.Show(Strings.FileReceived, name, blob.Path);
    });

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Shutdown();
        }
        base.Dispose(disposing);
    }

    private void Start(StartupCommand command)
    {
        AppPaths.CleanTemp();
        CleanStalePartialFiles();
        _toasts.Initialize();
        ApplyShellIntegration();
        _settings.PreferredPort = _tls.Start(_settings.PreferredPort);
        _clipboard = new ClipboardWatcher();
        _clipboard.Changed += OnLocalClipboardChanged;
        _hub.SessionsChanged += RequestStatusUpdate;
        _hub.BusyChanged += _ => RequestStatusUpdate();
        _hub.OfferDelivered += offer => _ = OnUiAsync(() => AddRecent("✓ " + offer.Name, null));
        _devices.Changed += RequestStatusUpdate;
        _gatt.StatusChanged += _ => RequestStatusUpdate();
        _instance.CommandReceived += lines => PostToUi(() => HandleCommand(StartupCommand.FromMessage(lines), lines.Contains("--show")));
        _instance.Start();
        _hub.Start();
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        UpdateStatus();
        _ = RunLoggedAsync("Bluetooth start", _gatt.StartAsync);
        if (_settings.DropZone)
        {
            ShowDropZone(true);
        }
        var firstRun = !_settings.FirstRunDone;
        _settings.FirstRunDone = true;
        HandleCommand(command, showRequested: !command.Background && (firstRun || _devices.List().Count == 0));
    }

    private void HandleCommand(StartupCommand command, bool showRequested)
    {
        if (command.Paths.Count > 0)
        {
            SendPaths(command.Paths);
        }
        if (command.Pair || (showRequested && _devices.List().Count == 0))
        {
            ShowPairing();
        }
        else if (showRequested)
        {
            ShowDevices();
        }
    }

    private void ApplyShellIntegration()
    {
        if (!ShellIntegration.IsInstalledBuild)
        {
            return;
        }
        try
        {
            ShellIntegration.RefreshStartCommand();
            ShellIntegration.SetContextMenu(_settings.ContextMenu);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            AppLog.Instance.Warn("Shell integration could not be updated", exception);
        }
    }

    private void OnLocalClipboardChanged()
    {
        if (!_settings.SyncClipboard || _devices.List().Count == 0)
        {
            return;
        }
        ClipboardItem? item;
        try
        {
            item = ClipboardAccess.Read();
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.ExternalException or IOException or ArgumentException)
        {
            AppLog.Instance.Warn("Reading the clipboard failed", exception);
            return;
        }
        switch (item)
        {
            case ClipboardText text when _hub.EchoGuard.ShouldSend(ClipboardEchoGuard.HashText(text.Text)):
                _ = RunLoggedAsync("Clipboard text", () => _hub.SendTextAsync(text.Text));
                break;
            case ClipboardImage image:
                var name = $"{Strings.Clipboard} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png";
                _ = RunLoggedAsync("Clipboard image", () => _hub.SendFileAsync(image.PngPath, BlobKinds.Image, name, "image/png", ownsFile: true));
                break;
        }
    }

    private bool TrySetClipboardImage(string path)
    {
        try
        {
            ClipboardAccess.SetImage(path);
            _clipboard?.IgnoreCurrentContent();
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException or IOException)
        {
            AppLog.Instance.Warn($"Could not place {path} on the clipboard", exception);
            return false;
        }
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e) => _networkDebounce.Change(NetworkSettleDelay, Timeout.InfiniteTimeSpan);

    private void OnNetworkSettled()
    {
        var previous = _lastHosts;
        var current = NetworkEndpoints.CurrentHosts();
        if (current.SequenceEqual(previous))
        {
            return;
        }
        AppLog.Instance.Info($"Network changed: {string.Join(", ", current)}");
        _ = RunLoggedAsync("Endpoint broadcast", _hub.BroadcastEndpointAsync);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume)
        {
            return;
        }
        _ = RunLoggedAsync("Resume", async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            _gatt.RestartAdvertising();
            await _hub.BroadcastEndpointAsync().ConfigureAwait(false);
        });
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color))
        {
            return;
        }
        PostToUi(() =>
        {
            Theme.Refresh();
            _trayState = (TrayState)(-1);
            ApplyMenuTheme();
            UpdateStatus();
        });
    }

    private string BuildPairingUri(byte[] secret) => PairingUri.Build(_pcId, _pcName, secret, _certificateFingerprint);

    private Task OnUiAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = PostToUi(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        if (!posted)
        {
            completion.TrySetCanceled();
        }
        return completion.Task;
    }

    private bool PostToUi(Action action)
    {
        if (_ui.IsDisposed || !_ui.IsHandleCreated)
        {
            return false;
        }
        try
        {
            _ui.BeginInvoke(action);
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
            AppLog.Instance.Warn("UI thread is gone; dropped a UI update", exception);
            return false;
        }
    }

    private void CleanStalePartialFiles()
    {
        var folder = _settings.ReceiveFolder;
        if (!Directory.Exists(folder))
        {
            return;
        }
        foreach (var file in Directory.EnumerateFiles(folder, ".clipdropper-*.part"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddHours(-1))
                {
                    File.Delete(file);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                AppLog.Instance.Warn($"Could not remove stale partial file {file}", exception);
            }
        }
    }

    private static async Task RunLoggedAsync(string what, Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error($"{what} failed", exception);
        }
    }

    private static string Preview(string text)
    {
        var singleLine = text.ReplaceLineEndings(" ").Trim();
        return singleLine.Length > 80 ? singleLine[..80] + "…" : singleLine;
    }

    private static string TruncateUtf8(string value, int maxBytes)
    {
        var result = value;
        while (Encoding.UTF8.GetByteCount(result) > maxBytes)
        {
            result = result[..^1];
        }
        return result;
    }

    private void Shutdown()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _networkDebounce.Dispose();
        _instance.Dispose();
        _clipboard?.Dispose();
        _gatt.Dispose();
        _hub.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _tls.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _tray.Visible = false;
        _tray.Dispose();
        _certificate.Dispose();
        _ui.Dispose();
    }
}
