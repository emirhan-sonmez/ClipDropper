using ClipDropper.App.Ble;
using ClipDropper.App.Platform;
using ClipDropper.App.Shell;
using ClipDropper.App.UI;

namespace ClipDropper.App;

internal sealed partial class TrayApp
{
    private const int MaxRecent = 6;
    private readonly ContextMenuStrip _menu = new();
    private readonly StatusHeaderItem _header = new();
    private readonly ToolStripMenuItem _recentMenu = new(Strings.Recent);
    private readonly List<(string Label, string? Path)> _recent = [];
    private ToolStripMenuItem _syncItem = null!;
    private ToolStripMenuItem _dropZoneItem = null!;
    private ToolStripMenuItem _startItem = null!;
    private ToolStripMenuItem _explorerItem = null!;
    private ToolStripMenuItem _notificationsItem = null!;
    private PairingForm? _pairingForm;
    private DevicesForm? _devicesForm;
    private DropZoneForm? _dropZone;

    private void BuildMenu()
    {
        _menu.Renderer = new TrayMenuRenderer();
        _menu.ShowImageMargin = false;
        _menu.ShowCheckMargin = true;
        _menu.Padding = new Padding(0, 6, 0, 6);
        _menu.Font = Theme.Body(9.75f);
        _menu.HandleCreated += (_, _) => NativeMethods.SetWindowAttribute(_menu.Handle, NativeMethods.DwmwaWindowCornerPreference, NativeMethods.DwmwcpRound);
        _menu.Opening += (_, _) => RefreshChecks();

        _syncItem = Toggle(Strings.SyncClipboard, () => _settings.SyncClipboard, value => _settings.SyncClipboard = value);
        _dropZoneItem = Toggle(Strings.ShowDropZone, () => _settings.DropZone, value =>
        {
            _settings.DropZone = value;
            ShowDropZone(value);
        });
        _startItem = Toggle(Strings.StartWithWindows, () => ShellIntegration.StartsWithWindows, ShellIntegration.SetStartWithWindows);
        _explorerItem = Toggle(Strings.ExplorerMenu, () => _settings.ContextMenu, value =>
        {
            _settings.ContextMenu = value;
            ShellIntegration.SetContextMenu(value);
        });
        _notificationsItem = Toggle(Strings.Notifications, () => _settings.Notifications, value => _settings.Notifications = value);

        var settings = new ToolStripMenuItem(Strings.Settings);
        settings.DropDownItems.AddRange(
        [
            _startItem,
            _explorerItem,
            _notificationsItem,
            new ToolStripSeparator(),
            Action(Strings.ChangeFolder, ChooseReceiveFolder),
            Action(Strings.ManageDevices, ShowDevices),
            Action(Strings.OpenLogs, () => Toasts.OpenFolder(EnsureFolder(AppPaths.Logs))),
        ]);

        _menu.Items.AddRange(
        [
            _header,
            new ToolStripSeparator(),
            Action(Strings.PairNewIphone, ShowPairing),
            Action(Strings.SendFiles, PickFilesToSend),
            Action(Strings.OpenReceived, () => Toasts.OpenFolder(EnsureFolder(_settings.ReceiveFolder))),
            _recentMenu,
            new ToolStripSeparator(),
            _syncItem,
            _dropZoneItem,
            settings,
            new ToolStripSeparator(),
            Action(Strings.Quit, ExitThread),
        ]);
        ApplyMenuTheme();
        RefreshRecentMenu();
        _tray.ContextMenuStrip = _menu;
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowMenuAtCursor();
            }
        };
    }

    private void ApplyMenuTheme()
    {
        var palette = Theme.Current;
        foreach (var strip in AllStrips(_menu))
        {
            strip.BackColor = palette.Surface;
            strip.ForeColor = palette.Text;
            foreach (ToolStripItem item in strip.Items)
            {
                item.ForeColor = palette.Text;
                if (item is ToolStripMenuItem or ToolStripSeparator)
                {
                    item.Padding = new Padding(6, 7, 6, 7);
                    item.Margin = new Padding(0, 1, 0, 1);
                }
            }
        }
        _menu.Invalidate();
    }

    private static IEnumerable<ToolStrip> AllStrips(ToolStrip root)
    {
        yield return root;
        foreach (var item in root.Items.OfType<ToolStripMenuItem>().Where(i => i.HasDropDownItems))
        {
            item.DropDown.Renderer = root.Renderer;
            if (item.DropDown is ToolStripDropDownMenu dropDown)
            {
                dropDown.ShowImageMargin = false;
                dropDown.ShowCheckMargin = true;
                dropDown.Padding = new Padding(0, 6, 0, 6);
            }
            foreach (var child in AllStrips(item.DropDown))
            {
                yield return child;
            }
        }
    }

    private void ShowMenuAtCursor()
    {
        try
        {
            var method = typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            method?.Invoke(_tray, null);
        }
        catch (System.Reflection.TargetInvocationException exception)
        {
            AppLog.Instance.Warn("Could not open the tray menu", exception);
        }
    }

    private static ToolStripMenuItem Action(string text, Action action)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => action();
        return item;
    }

    private static ToolStripMenuItem Toggle(string text, Func<bool> read, Action<bool> write)
    {
        var item = new ToolStripMenuItem(text) { Tag = read };
        item.Click += (_, _) =>
        {
            try
            {
                write(!read());
                item.Checked = read();
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                AppLog.Instance.Warn($"Could not change {text}", exception);
            }
        };
        return item;
    }

    private void RefreshChecks()
    {
        foreach (var item in new[] { _syncItem, _dropZoneItem, _startItem, _explorerItem, _notificationsItem })
        {
            if (item.Tag is Func<bool> read)
            {
                item.Checked = read();
            }
        }
    }

    private void RequestStatusUpdate()
    {
        if (!_ui.IsDisposed)
        {
            _ui.BeginInvoke(UpdateStatus);
        }
    }

    private void UpdateStatus()
    {
        var palette = Theme.Current;
        var connected = _hub.ConnectedDevices;
        var state = _hub.IsBusy ? TrayState.Busy : connected.Count > 0 ? TrayState.Connected : TrayState.Idle;
        var status = _gatt.Status switch
        {
            BleStatus.Off => Strings.StatusBluetoothOff,
            BleStatus.Unsupported => Strings.StatusBluetoothUnsupported,
            BleStatus.Failed => Strings.StatusBluetoothFailed,
            _ when _hub.IsBusy => Strings.StatusTransferring,
            _ when connected.Count > 0 => Strings.StatusConnected(string.Join(", ", connected.Select(d => d.Name))),
            BleStatus.Starting => Strings.StatusStarting,
            _ when _devices.List().Count == 0 => Strings.StatusNoDevices,
            _ => Strings.StatusWaiting,
        };
        var dot = state == TrayState.Idle ? palette.Idle : palette.AccentFill;
        _header.Update(status, dot);
        var tooltip = $"{Strings.AppName} · {status}";
        _tray.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;
        if (state != _trayState)
        {
            _trayState = state;
            var previous = _tray.Icon;
            _tray.Icon = TrayIcons.LoadTray(state);
            previous?.Dispose();
        }
    }

    private void AddRecent(string label, string? path)
    {
        _recent.Insert(0, (label.Length > 60 ? label[..60] + "…" : label, path));
        if (_recent.Count > MaxRecent)
        {
            _recent.RemoveAt(_recent.Count - 1);
        }
        RefreshRecentMenu();
    }

    private void RefreshRecentMenu()
    {
        _recentMenu.DropDownItems.Clear();
        if (_recent.Count == 0)
        {
            _recentMenu.DropDownItems.Add(new ToolStripMenuItem(Strings.NothingYet) { Enabled = false });
        }
        foreach (var (label, path) in _recent)
        {
            var item = new ToolStripMenuItem(label) { Enabled = path is not null };
            if (path is not null)
            {
                item.Click += (_, _) => Toasts.ShowInFolder(path);
            }
            _recentMenu.DropDownItems.Add(item);
        }
        ApplyMenuTheme();
    }

    private void ShowPairing()
    {
        if (_pairingForm is { IsDisposed: false })
        {
            _pairingForm.Activate();
            return;
        }
        _pairingForm = new PairingForm(_pairing, BuildPairingUri);
        _pairingForm.FormClosed += (_, _) => _pairingForm = null;
        _pairingForm.Show();
        _pairingForm.Activate();
    }

    private void ShowDevices()
    {
        if (_devicesForm is { IsDisposed: false })
        {
            _devicesForm.Activate();
            return;
        }
        _devicesForm = new DevicesForm(_devices, () => _hub.ConnectedDevices.Select(d => d.Id).ToHashSet(), ShowPairing);
        _devicesForm.FormClosed += (_, _) => _devicesForm = null;
        _devicesForm.Show();
        _devicesForm.Activate();
    }

    private void ShowDropZone(bool visible)
    {
        if (!visible)
        {
            _dropZone?.Close();
            return;
        }
        if (_dropZone is { IsDisposed: false })
        {
            _dropZone.Activate();
            return;
        }
        _dropZone = new DropZoneForm(SendPaths);
        _dropZone.FormClosed += (_, _) =>
        {
            _dropZone = null;
            if (_settings.DropZone && !_shuttingDown)
            {
                _settings.DropZone = false;
            }
        };
        _dropZone.Show();
    }

    private bool _shuttingDown;

    protected override void ExitThreadCore()
    {
        _shuttingDown = true;
        _pairingForm?.Close();
        _devicesForm?.Close();
        _dropZone?.Close();
        base.ExitThreadCore();
    }

    private void PickFilesToSend()
    {
        using var dialog = new OpenFileDialog { Multiselect = true, Title = Strings.SendToIphone, CheckFileExists = true };
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            SendPaths(dialog.FileNames);
        }
    }

    private void ChooseReceiveFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = Strings.ChooseFolderDescription,
            UseDescriptionForTitle = true,
            SelectedPath = _settings.ReceiveFolder,
            ShowNewFolderButton = true,
        };
        if (dialog.ShowDialog() == DialogResult.OK && Directory.Exists(dialog.SelectedPath))
        {
            _settings.ReceiveFolder = dialog.SelectedPath;
        }
    }

    private static string EnsureFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        return folder;
    }
}
