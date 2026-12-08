using System.Drawing.Drawing2D;

namespace ClipDropper.App.UI;

internal sealed class PillButton : Control
{
    private bool _hover;
    private bool _pressed;

    public PillButton(string text, bool primary)
    {
        Text = text;
        IsPrimary = primary;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        Font = Theme.Body(9.75f, FontStyle.Bold);
        Size = new Size(120, 36);
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsPrimary { get; set; }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hover = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _pressed = e.Button == MouseButtons.Left;
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        Invalidate();
        base.OnGotFocus(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var palette = Theme.Current;
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(Parent?.BackColor ?? palette.Background);
        var bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundedRectangle(bounds, Height / 2f);
        var (fill, text, border) = Colors(palette);
        using (var brush = new SolidBrush(fill))
        {
            graphics.FillPath(brush, path);
        }
        if (border.A > 0)
        {
            using var pen = new Pen(border, Focused ? 2f : 1f);
            graphics.DrawPath(pen, path);
        }
        TextRenderer.DrawText(graphics, Text, Font, Rectangle.Round(bounds), text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private (Color Fill, Color Text, Color Border) Colors(Palette palette)
    {
        if (!Enabled)
        {
            return (palette.Surface, palette.SubtleText, palette.Border);
        }
        if (IsPrimary)
        {
            var fill = _pressed || _hover ? palette.AccentFillHover : palette.AccentFill;
            return (fill, palette.OnAccent, Focused ? palette.Text : Color.Transparent);
        }
        var surface = _pressed ? palette.SurfacePressed : _hover ? palette.SurfaceHover : palette.Surface;
        return (surface, palette.Text, Focused ? palette.AccentText : palette.Border);
    }
}
