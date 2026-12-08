using System.Drawing.Drawing2D;

namespace ClipDropper.App.UI;

internal sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
{
    private const float ItemRadius = 6f;
    private const int ItemInset = 4;

    public TrayMenuRenderer() : base(new ProfessionalColorTable { UseSystemColors = false })
    {
        RoundedEdges = true;
    }

    private static Palette Palette => Theme.Current;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Palette.Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Palette.Border);
        var bounds = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        e.Graphics.DrawRectangle(pen, bounds);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled || e.Item is StatusHeaderItem)
        {
            return;
        }
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new RectangleF(ItemInset, 1, e.Item.Width - ItemInset * 2, e.Item.Height - 2);
        using var path = Theme.RoundedRectangle(bounds, ItemRadius);
        using var brush = new SolidBrush(Palette.SurfaceHover);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Palette.Text : Palette.SubtleText;
        e.TextFormat |= TextFormatFlags.NoPrefix;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var size = Math.Min(e.ImageRectangle.Width, e.ImageRectangle.Height) - 2;
        var box = new RectangleF(e.ImageRectangle.X + (e.ImageRectangle.Width - size) / 2f, e.ImageRectangle.Y + (e.ImageRectangle.Height - size) / 2f, size, size);
        using (var path = Theme.RoundedRectangle(box, 4))
        using (var fill = new SolidBrush(Palette.AccentFill))
        {
            graphics.FillPath(fill, path);
        }
        using var pen = new Pen(Palette.OnAccent, Math.Max(1.6f, size / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        graphics.DrawLines(pen,
        [
            new PointF(box.Left + size * 0.25f, box.Top + size * 0.52f),
            new PointF(box.Left + size * 0.43f, box.Top + size * 0.7f),
            new PointF(box.Left + size * 0.76f, box.Top + size * 0.32f),
        ]);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Palette.Border);
        var y = e.Item.Height / 2;
        e.Graphics.DrawLine(pen, ItemInset * 3, y, e.Item.Width - ItemInset * 3, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Palette.SubtleText;
        base.OnRenderArrow(e);
    }
}

internal sealed class StatusHeaderItem : ToolStripItem
{
    private string _status = string.Empty;
    private Color _dot = Color.Gray;

    public StatusHeaderItem()
    {
        Enabled = false;
        AutoSize = false;
        Height = 52;
        Width = 280;
    }

    public void Update(string status, Color dot)
    {
        _status = status;
        _dot = dot;
        Invalidate();
    }

    public override Size GetPreferredSize(Size constrainingSize) => new(280, 52);

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = Theme.Current;
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var titleFont = Theme.Display(11f);
        using var statusFont = Theme.Body(9f);
        TextRenderer.DrawText(graphics, Strings.AppName, titleFont, new Point(14, 7), palette.Text, TextFormatFlags.NoPrefix);
        using (var brush = new SolidBrush(_dot))
        {
            graphics.FillEllipse(brush, 15, 33, 8, 8);
        }
        var statusBounds = new Rectangle(29, 28, Width - 40, 18);
        TextRenderer.DrawText(graphics, _status, statusFont, statusBounds, palette.SubtleText, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
    }
}
