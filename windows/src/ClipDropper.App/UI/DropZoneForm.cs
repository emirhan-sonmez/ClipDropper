using System.Drawing.Drawing2D;
using ClipDropper.App.Platform;

namespace ClipDropper.App.UI;

internal sealed class DropZoneForm : Form
{
    private const int CornerRadius = 16;
    private readonly Action<IReadOnlyList<string>> _send;
    private readonly Palette _palette = Theme.Current;
    private bool _dragging;
    private Point _moveOrigin;

    public DropZoneForm(Action<IReadOnlyList<string>> send)
    {
        _send = send;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        AllowDrop = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(248, 132);
        BackColor = _palette.Surface;
        DoubleBuffered = true;
        Text = Strings.AppName;
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(area.Right - Width - 24, area.Bottom - Height - 24);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            const int toolWindow = 0x00000080;
            const int dropShadow = 0x00020000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= toolWindow;
            parameters.ClassStyle |= dropShadow;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetWindowAttribute(Handle, NativeMethods.DwmwaWindowCornerPreference, NativeMethods.DwmwcpRound);
        NativeMethods.SetWindowAttribute(Handle, NativeMethods.DwmwaUseImmersiveDarkMode, _palette.IsDark ? 1 : 0);
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effect = DragDropEffects.Copy;
            _dragging = true;
            Invalidate();
        }
        base.OnDragEnter(e);
    }

    protected override void OnDragLeave(EventArgs e)
    {
        _dragging = false;
        Invalidate();
        base.OnDragLeave(e);
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        _dragging = false;
        Invalidate();
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            _send(paths);
        }
        base.OnDragDrop(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (CloseBounds.Contains(e.Location))
            {
                Close();
                return;
            }
            _moveOrigin = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Location = new Point(Location.X + e.X - _moveOrigin.X, Location.Y + e.Y - _moveOrigin.Y);
        }
        Cursor = CloseBounds.Contains(e.Location) ? Cursors.Hand : Cursors.SizeAll;
        base.OnMouseMove(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(_palette.Surface);
        var inner = new RectangleF(10, 10, ClientSize.Width - 20, ClientSize.Height - 20);
        using (var path = Theme.RoundedRectangle(inner, CornerRadius - 4))
        using (var fill = new SolidBrush(_dragging ? Color.FromArgb(40, _palette.AccentFill) : _palette.Background))
        using (var pen = new Pen(_dragging ? _palette.AccentFill : _palette.Border, _dragging ? 2f : 1.5f) { DashStyle = DashStyle.Dash, DashPattern = [4f, 3f] })
        {
            graphics.FillPath(fill, path);
            graphics.DrawPath(pen, path);
        }
        DrawArrow(graphics, new PointF(ClientSize.Width / 2f, 40));
        using var titleFont = Theme.Body(10f, FontStyle.Bold);
        using var hintFont = Theme.Body(8.5f);
        var center = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(graphics, Strings.DropHere, titleFont, new Rectangle(14, 64, ClientSize.Width - 28, 22), _palette.Text, center);
        TextRenderer.DrawText(graphics, Strings.DropHint, hintFont, new Rectangle(14, 86, ClientSize.Width - 28, 20), _palette.SubtleText, center);
        using var closePen = new Pen(_palette.SubtleText, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var x = CloseBounds;
        graphics.DrawLine(closePen, x.Left + 5, x.Top + 5, x.Right - 5, x.Bottom - 5);
        graphics.DrawLine(closePen, x.Right - 5, x.Top + 5, x.Left + 5, x.Bottom - 5);
    }

    private Rectangle CloseBounds => new(ClientSize.Width - 34, 16, 18, 18);

    private void DrawArrow(Graphics graphics, PointF top)
    {
        using var pen = new Pen(_palette.AccentFill, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawLine(pen, top.X, top.Y - 12, top.X, top.Y + 8);
        graphics.DrawLines(pen, [new PointF(top.X - 8, top.Y), new PointF(top.X, top.Y + 8), new PointF(top.X + 8, top.Y)]);
        graphics.DrawLine(pen, top.X - 12, top.Y + 15, top.X + 12, top.Y + 15);
    }
}
