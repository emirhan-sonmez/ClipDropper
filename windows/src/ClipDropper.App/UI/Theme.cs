using Microsoft.Win32;

namespace ClipDropper.App.UI;

internal sealed record Palette(
    bool IsDark,
    Color Background,
    Color Surface,
    Color SurfaceHover,
    Color SurfacePressed,
    Color Border,
    Color Text,
    Color SubtleText,
    Color AccentText,
    Color AccentFill,
    Color AccentFillHover,
    Color OnAccent,
    Color Success,
    Color Idle);

internal static class Theme
{
    public static readonly Color Accent = ColorTranslator.FromHtml("#FF7A2E");
    public static readonly Color AccentOnLight = ColorTranslator.FromHtml("#E2590F");
    public static readonly Color AccentOnDark = ColorTranslator.FromHtml("#FFA066");

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static readonly Palette DarkPalette = new(
        IsDark: true,
        Background: ColorTranslator.FromHtml("#121317"),
        Surface: ColorTranslator.FromHtml("#1B1C21"),
        SurfaceHover: ColorTranslator.FromHtml("#26272E"),
        SurfacePressed: ColorTranslator.FromHtml("#2F3038"),
        Border: ColorTranslator.FromHtml("#2C2E36"),
        Text: ColorTranslator.FromHtml("#F3F2F0"),
        SubtleText: ColorTranslator.FromHtml("#9C9DA6"),
        AccentText: AccentOnDark,
        AccentFill: Accent,
        AccentFillHover: AccentOnDark,
        OnAccent: ColorTranslator.FromHtml("#121317"),
        Success: ColorTranslator.FromHtml("#5BD08A"),
        Idle: ColorTranslator.FromHtml("#6E707A"));

    private static readonly Palette LightPalette = new(
        IsDark: false,
        Background: ColorTranslator.FromHtml("#F5F3EF"),
        Surface: ColorTranslator.FromHtml("#FFFFFF"),
        SurfaceHover: ColorTranslator.FromHtml("#EDEAE4"),
        SurfacePressed: ColorTranslator.FromHtml("#E4E0D9"),
        Border: ColorTranslator.FromHtml("#E1DDD5"),
        Text: ColorTranslator.FromHtml("#1B1C20"),
        SubtleText: ColorTranslator.FromHtml("#686A72"),
        AccentText: AccentOnLight,
        AccentFill: AccentOnLight,
        AccentFillHover: ColorTranslator.FromHtml("#C94C08"),
        OnAccent: Color.White,
        Success: ColorTranslator.FromHtml("#1F8F4E"),
        Idle: ColorTranslator.FromHtml("#9A9CA3"));

    private static readonly Lazy<string> TextFamily = new(() => PickFamily("Segoe UI Variable Text", "Segoe UI"));
    private static readonly Lazy<string> DisplayFamily = new(() => PickFamily("Segoe UI Variable Display", "Segoe UI Semibold", "Segoe UI"));

    private static Palette? _current;

    public static Palette Current => _current ??= AppsUseDarkTheme ? DarkPalette : LightPalette;

    public static void Refresh() => _current = null;

    public static bool AppsUseDarkTheme => ReadPersonalize("AppsUseLightTheme") == 0;

    public static bool TaskbarIsDark => ReadPersonalize("SystemUsesLightTheme") == 0;

    public static Font Body(float size = 9.75f, FontStyle style = FontStyle.Regular) => new(TextFamily.Value, size, style, GraphicsUnit.Point);

    public static Font Display(float size, FontStyle style = FontStyle.Bold) => new(DisplayFamily.Value, size, style, GraphicsUnit.Point);

    public static System.Drawing.Drawing2D.GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int ReadPersonalize(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue(name) is int value ? value : 1;
    }

    private static string PickFamily(params string[] candidates)
    {
        var installed = FontFamily.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return candidates.FirstOrDefault(installed.Contains) ?? SystemFonts.MessageBoxFont?.FontFamily.Name ?? "Segoe UI";
    }
}
