using System.Drawing.Drawing2D;
using ClipDropper.Core.Devices;
using ClipDropper.Core.Pairing;
using QRCoder;

namespace ClipDropper.App.UI;

internal sealed class PairingForm : ThemedForm
{
    private readonly PairingWindow _pairing;
    private readonly Func<byte[], string> _buildUri;
    private readonly PictureBox _qr;
    private readonly Label _title;
    private readonly Label _subtitle;
    private readonly Label _countdown;
    private readonly ProgressStrip _progress;
    private readonly PillButton _primary;
    private readonly PillButton _secondary;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private DateTimeOffset _expiresAt;
    private bool _paired;

    public PairingForm(PairingWindow pairing, Func<byte[], string> buildUri)
    {
        _pairing = pairing;
        _buildUri = buildUri;
        Text = Strings.PairTitle;
        ClientSize = new Size(380, 560);
        TopMost = true;

        _title = MakeLabel(Strings.PairTitle, Theme.Display(17f), Palette.Text);
        _title.SetBounds(28, 24, 324, 36);
        _subtitle = MakeLabel(Strings.PairSubtitle, Theme.Body(10f), Palette.SubtleText);
        _subtitle.SetBounds(28, 62, 324, 44);
        _qr = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
        _qr.SetBounds(50, 120, 280, 280);
        _countdown = MakeLabel(string.Empty, Theme.Body(9.5f), Palette.SubtleText);
        _countdown.TextAlign = ContentAlignment.MiddleCenter;
        _countdown.SetBounds(28, 414, 324, 22);
        _progress = new ProgressStrip();
        _progress.SetBounds(60, 442, 260, 4);
        _primary = new PillButton(Strings.Cancel, primary: false);
        _primary.SetBounds(28, 492, 158, 40);
        _secondary = new PillButton(Strings.NewCode, primary: true) { Visible = false };
        _secondary.SetBounds(194, 492, 158, 40);
        _primary.Click += (_, _) => Close();
        _secondary.Click += (_, _) => StartNewCode();
        Controls.AddRange([_title, _subtitle, _qr, _countdown, _progress, _primary, _secondary]);

        _timer.Tick += (_, _) => UpdateCountdown();
        _pairing.DevicePaired += OnDevicePaired;
        _pairing.Closed += OnPairingClosed;
        StartNewCode();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _timer.Dispose();
        _pairing.DevicePaired -= OnDevicePaired;
        _pairing.Closed -= OnPairingClosed;
        if (!_paired)
        {
            _pairing.Cancel();
        }
        _qr.Image?.Dispose();
        base.OnFormClosed(e);
    }

    private void StartNewCode()
    {
        var ticket = _pairing.Open();
        _expiresAt = ticket.ExpiresAt;
        SetQr(_buildUri(ticket.Secret));
        _qr.Visible = true;
        _secondary.Visible = false;
        _primary.Text = Strings.Cancel;
        _primary.SetBounds(111, 492, 158, 40);
        _countdown.ForeColor = Palette.SubtleText;
        _progress.Visible = true;
        _timer.Start();
        UpdateCountdown();
    }

    private void SetQr(string uri)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(10, [0x12, 0x13, 0x17, 0xFF], [0xFF, 0xFF, 0xFF, 0xFF], drawQuietZones: true);
        using var stream = new MemoryStream(png);
        var previous = _qr.Image;
        _qr.Image = RoundCorners(new Bitmap(stream));
        previous?.Dispose();
    }

    private static Bitmap RoundCorners(Bitmap source)
    {
        var result = new Bitmap(source.Width, source.Height);
        using (var graphics = Graphics.FromImage(result))
        using (var path = Theme.RoundedRectangle(new RectangleF(0, 0, source.Width, source.Height), source.Width / 14f))
        using (var brush = new TextureBrush(source))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.FillPath(brush, path);
        }
        source.Dispose();
        return result;
    }

    private void UpdateCountdown()
    {
        if (_paired)
        {
            return;
        }
        var remaining = _expiresAt - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero || !_pairing.IsOpen)
        {
            ShowExpired(remaining <= TimeSpan.Zero ? Strings.PairExpired : Strings.PairLocked);
            return;
        }
        _countdown.Text = Strings.PairExpiresIn((int)Math.Ceiling(remaining.TotalSeconds));
        _progress.Fraction = (float)(remaining / PairingWindow.Lifetime);
    }

    private void ShowExpired(string message)
    {
        _timer.Stop();
        _qr.Visible = false;
        _progress.Visible = false;
        _countdown.Text = message;
        _countdown.ForeColor = Palette.AccentText;
        _primary.Text = Strings.Close;
        _primary.SetBounds(28, 492, 158, 40);
        _secondary.Visible = true;
    }

    private void OnDevicePaired(DeviceRecord device)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }
        BeginInvoke(() =>
        {
            _paired = true;
            _timer.Stop();
            _qr.Visible = false;
            _progress.Visible = false;
            _title.Text = Strings.PairSucceeded(device.Name);
            _countdown.ForeColor = Palette.Success;
            _countdown.Text = "✓";
            _countdown.Font = Theme.Display(40f);
            _countdown.SetBounds(28, 200, 324, 120);
            _secondary.Visible = false;
            _primary.Text = Strings.Done;
            _primary.IsPrimary = true;
            _primary.SetBounds(111, 492, 158, 40);
            var closer = new System.Windows.Forms.Timer { Interval = 2500 };
            closer.Tick += (_, _) =>
            {
                closer.Dispose();
                Close();
            };
            closer.Start();
        });
    }

    private void OnPairingClosed()
    {
        if (IsDisposed || !IsHandleCreated || _paired)
        {
            return;
        }
        BeginInvoke(UpdateCountdown);
    }

    private sealed class ProgressStrip : Control
    {
        private float _fraction = 1f;

        public ProgressStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public float Fraction
        {
            get => _fraction;
            set
            {
                _fraction = Math.Clamp(value, 0f, 1f);
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var palette = Theme.Current;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(palette.Background);
            var full = new RectangleF(0, 0, Width, Height);
            using (var track = Theme.RoundedRectangle(full, Height / 2f))
            using (var brush = new SolidBrush(palette.Border))
            {
                e.Graphics.FillPath(brush, track);
            }
            if (_fraction <= 0)
            {
                return;
            }
            using var bar = Theme.RoundedRectangle(new RectangleF(0, 0, Math.Max(Height, Width * _fraction), Height), Height / 2f);
            using var fill = new SolidBrush(palette.AccentFill);
            e.Graphics.FillPath(fill, bar);
        }
    }
}
