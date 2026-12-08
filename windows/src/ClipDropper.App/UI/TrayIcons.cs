using ClipDropper.App.Platform;

namespace ClipDropper.App.UI;

internal enum TrayState
{
    Idle,
    Connected,
    Busy,
}

internal static class TrayIcons
{
    private const string ResourcePrefix = "ClipDropper.Assets.";

    public static Icon LoadAppIcon(int size = 32) => Load("app.ico", size);

    public static Icon LoadTray(TrayState state)
    {
        var variant = Theme.TaskbarIsDark ? "dark" : "light";
        var name = state switch
        {
            TrayState.Connected => "connected",
            TrayState.Busy => "busy",
            _ => "idle",
        };
        return Load($"tray-{name}-{variant}.ico", SystemInformation.SmallIconSize.Width);
    }

    private static Icon Load(string fileName, int size)
    {
        using var stream = typeof(TrayIcons).Assembly.GetManifestResourceStream(ResourcePrefix + fileName);
        if (stream is null)
        {
            AppLog.Instance.Warn($"Icon resource {fileName} is missing");
            return (Icon)SystemIcons.Application.Clone();
        }
        return new Icon(stream, size, size);
    }
}
