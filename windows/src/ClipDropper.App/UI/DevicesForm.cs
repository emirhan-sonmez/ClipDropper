using ClipDropper.Core.Devices;

namespace ClipDropper.App.UI;

internal sealed class DevicesForm : ThemedForm
{
    private const int RowHeight = 64;
    private readonly IDeviceStore _devices;
    private readonly Func<IReadOnlyCollection<string>> _connectedIds;
    private readonly ListBox _list;
    private readonly Label _empty;
    private readonly PillButton _rename;
    private readonly PillButton _remove;

    public DevicesForm(IDeviceStore devices, Func<IReadOnlyCollection<string>> connectedIds, Action pairNew)
    {
        _devices = devices;
        _connectedIds = connectedIds;
        Text = Strings.DevicesTitle;
        ClientSize = new Size(440, 470);

        var title = MakeLabel(Strings.DevicesTitle, Theme.Display(17f), Palette.Text);
        title.SetBounds(24, 20, 392, 36);
        _list = new ListBox
        {
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = RowHeight,
            BorderStyle = BorderStyle.None,
            BackColor = Palette.Background,
            ForeColor = Palette.Text,
            IntegralHeight = false,
        };
        _list.SetBounds(16, 68, 408, 300);
        _list.DrawItem += OnDrawItem;
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => RenameSelected();
        _empty = MakeLabel(Strings.DevicesEmpty, Theme.Body(10f), Palette.SubtleText);
        _empty.TextAlign = ContentAlignment.MiddleCenter;
        _empty.SetBounds(24, 160, 392, 60);

        _rename = new PillButton(Strings.Rename, primary: false);
        _rename.SetBounds(24, 388, 124, 38);
        _remove = new PillButton(Strings.Remove, primary: false);
        _remove.SetBounds(156, 388, 124, 38);
        var pair = new PillButton(Strings.PairNewIphone.TrimEnd('…'), primary: true);
        pair.SetBounds(288, 388, 128, 38);
        _rename.Click += (_, _) => RenameSelected();
        _remove.Click += (_, _) => RemoveSelected();
        pair.Click += (_, _) => pairNew();

        Controls.AddRange([title, _empty, _list, _rename, _remove, pair]);
        _devices.Changed += OnDevicesChanged;
        Reload();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _devices.Changed -= OnDevicesChanged;
        base.OnFormClosed(e);
    }

    private void OnDevicesChanged()
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(Reload);
        }
    }

    private void Reload()
    {
        var selected = (_list.SelectedItem as DeviceRecord)?.Id;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var device in _devices.List())
        {
            _list.Items.Add(device);
            if (device.Id == selected)
            {
                _list.SelectedItem = device;
            }
        }
        _list.EndUpdate();
        _empty.Visible = _list.Items.Count == 0;
        _list.Visible = _list.Items.Count > 0;
        if (_list.SelectedIndex < 0 && _list.Items.Count > 0)
        {
            _list.SelectedIndex = 0;
        }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var hasSelection = _list.SelectedItem is DeviceRecord;
        _rename.Enabled = hasSelection;
        _remove.Enabled = hasSelection;
    }

    private void RenameSelected()
    {
        if (_list.SelectedItem is not DeviceRecord device)
        {
            return;
        }
        using var dialog = new RenameDialog(device.Name);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.Value.Length > 0)
        {
            _devices.Rename(device.Id, dialog.Value);
        }
    }

    private void RemoveSelected()
    {
        if (_list.SelectedItem is not DeviceRecord device)
        {
            return;
        }
        var answer = MessageBox.Show(this, Strings.RemoveConfirm(device.Name), Strings.DevicesTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.Yes)
        {
            _devices.Remove(device.Id);
        }
    }

    private void OnDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || _list.Items[e.Index] is not DeviceRecord device)
        {
            return;
        }
        var graphics = e.Graphics;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var background = new SolidBrush(Palette.Background))
        {
            graphics.FillRectangle(background, e.Bounds);
        }
        var card = new RectangleF(e.Bounds.X + 4, e.Bounds.Y + 4, e.Bounds.Width - 8, e.Bounds.Height - 8);
        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var path = Theme.RoundedRectangle(card, 10))
        using (var fill = new SolidBrush(selected ? Palette.SurfaceHover : Palette.Surface))
        using (var border = new Pen(selected ? Palette.AccentText : Palette.Border))
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(border, path);
        }
        var connected = _connectedIds().Contains(device.Id);
        using var nameFont = Theme.Body(10.5f, FontStyle.Bold);
        using var detailFont = Theme.Body(9f);
        var textLeft = (int)card.X + 16;
        TextRenderer.DrawText(graphics, device.Name, nameFont, new Rectangle(textLeft, (int)card.Y + 8, (int)card.Width - 32, 22), Palette.Text, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        var detail = Strings.PairedOn(device.PairedAt) + (connected ? " · " + Strings.ConnectedNow : string.Empty);
        TextRenderer.DrawText(graphics, detail, detailFont, new Rectangle(textLeft, (int)card.Y + 30, (int)card.Width - 32, 18), connected ? Palette.AccentText : Palette.SubtleText, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    private sealed class RenameDialog : ThemedForm
    {
        private readonly TextBox _input;

        public RenameDialog(string current)
        {
            Text = Strings.RenameTitle;
            ClientSize = new Size(380, 170);
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            var title = MakeLabel(Strings.RenameTitle, Theme.Display(13f), Palette.Text);
            title.SetBounds(24, 18, 332, 28);
            _input = new TextBox
            {
                Text = current,
                MaxLength = 64,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Palette.Surface,
                ForeColor = Palette.Text,
                Font = Theme.Body(10.5f),
            };
            _input.SetBounds(24, 58, 332, 30);
            var cancel = new PillButton(Strings.Cancel, primary: false);
            cancel.SetBounds(150, 112, 100, 36);
            var save = new PillButton(Strings.Save, primary: true);
            save.SetBounds(256, 112, 100, 36);
            cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
            save.Click += (_, _) => DialogResult = DialogResult.OK;
            _input.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    DialogResult = DialogResult.OK;
                }
            };
            Controls.AddRange([title, _input, cancel, save]);
        }

        public string Value => _input.Text.Trim();
    }
}
