using ClipDropper.App.Platform;

namespace ClipDropper.App.UI;

internal class ThemedForm : Form
{
    public ThemedForm()
    {
        Palette = Theme.Current;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = Theme.Body();
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        Icon = TrayIcons.LoadAppIcon();
        DoubleBuffered = true;
    }

    protected Palette Palette { get; }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.SetWindowAttribute(Handle, NativeMethods.DwmwaUseImmersiveDarkMode, Palette.IsDark ? 1 : 0);
        NativeMethods.SetWindowAttribute(Handle, NativeMethods.DwmwaWindowCornerPreference, NativeMethods.DwmwcpRound);
    }

    protected Label MakeLabel(string text, Font font, Color color) => new()
    {
        Text = text,
        Font = font,
        ForeColor = color,
        BackColor = Color.Transparent,
        AutoSize = false,
        UseMnemonic = false,
    };
}
