using ClipDropper.App.Platform;
using ClipDropper.App.UI;
using Microsoft.Win32;

namespace ClipDropper.App.Shell;

internal static class ShellIntegration
{
    public const string AppUserModelId = "EmirhanSonmez.ClipDropper";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ClipDropper";
    private const string VerbName = "ClipDropper.SendToIphone";
    private static readonly string[] VerbParents = [@"Software\Classes\*\shell", @"Software\Classes\Directory\shell"];

    public static bool IsInstalledBuild =>
        Path.GetFileName(AppPaths.ExecutablePath).Equals("ClipDropper.exe", StringComparison.OrdinalIgnoreCase);

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string;
        }
    }

    public static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
        {
            key.SetValue(RunValueName, $"\"{AppPaths.ExecutablePath}\" --background", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    public static void RefreshStartCommand()
    {
        if (StartsWithWindows)
        {
            SetStartWithWindows(true);
        }
    }

    public static void SetContextMenu(bool enabled)
    {
        foreach (var parent in VerbParents)
        {
            var path = parent + "\\" + VerbName;
            if (!enabled)
            {
                Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
                continue;
            }
            using var verb = Registry.CurrentUser.CreateSubKey(path, writable: true);
            verb.SetValue("MUIVerb", Strings.SendToIphone, RegistryValueKind.String);
            verb.SetValue("Icon", $"\"{AppPaths.ExecutablePath}\",0", RegistryValueKind.String);
            using var command = verb.CreateSubKey("command", writable: true);
            command.SetValue(null, $"\"{AppPaths.ExecutablePath}\" --send \"%1\"", RegistryValueKind.String);
        }
    }

    public static void RegisterNotificationIdentity(string iconPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppUserModelId, writable: true);
        key.SetValue("DisplayName", "ClipDropper", RegistryValueKind.String);
        key.SetValue("IconUri", iconPath, RegistryValueKind.String);
        key.SetValue("IconBackgroundColor", "00000000", RegistryValueKind.String);
        NativeMethods.SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
    }
}
