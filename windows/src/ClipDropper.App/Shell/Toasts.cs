using System.Diagnostics;
using System.Security;
using ClipDropper.App.Platform;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace ClipDropper.App.Shell;

internal sealed class Toasts
{
    private const int MaxTracked = 20;
    private readonly AppSettings _settings;
    private readonly NotifyIcon _fallback;
    private readonly Queue<ToastNotification> _tracked = new();
    private ToastNotifier? _notifier;

    public Toasts(AppSettings settings, NotifyIcon fallback)
    {
        _settings = settings;
        _fallback = fallback;
    }

    public void Initialize()
    {
        try
        {
            var icon = Path.Combine(AppPaths.DataRoot, "toast-icon.png");
            ExtractIcon(icon);
            ShellIntegration.RegisterNotificationIdentity(icon);
            _notifier = ToastNotificationManager.CreateToastNotifier(ShellIntegration.AppUserModelId);
        }
        catch (Exception exception)
        {
            AppLog.Instance.Warn("Toast notifications unavailable, using balloon tips", exception);
            _notifier = null;
        }
    }

    public void Show(string title, string body, string? filePath = null)
    {
        if (!_settings.Notifications)
        {
            return;
        }
        if (_notifier is null || !TryShowToast(title, body, filePath))
        {
            _fallback.BalloonTipTitle = title;
            _fallback.BalloonTipText = body;
            _fallback.ShowBalloonTip(3000);
        }
    }

    public static void OpenFile(string path) => Launch(new ProcessStartInfo(path) { UseShellExecute = true });

    public static void ShowInFolder(string path) => Launch(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });

    public static void OpenFolder(string folder) => Launch(new ProcessStartInfo(folder) { UseShellExecute = true });

    private bool TryShowToast(string title, string body, string? filePath)
    {
        try
        {
            var document = new XmlDocument();
            document.LoadXml(BuildXml(title, body, filePath));
            var toast = new ToastNotification(document);
            toast.Activated += OnActivated;
            _notifier!.Show(toast);
            _tracked.Enqueue(toast);
            while (_tracked.Count > MaxTracked)
            {
                _tracked.Dequeue().Activated -= OnActivated;
            }
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Instance.Warn("Showing a toast failed", exception);
            return false;
        }
    }

    private static string BuildXml(string title, string body, string? filePath)
    {
        var launch = filePath is null ? string.Empty : $" launch=\"{Escape("open|" + filePath)}\"";
        var actions = filePath is null
            ? string.Empty
            : $"<actions><action content=\"{Escape(UI.Strings.Open)}\" arguments=\"{Escape("open|" + filePath)}\" activationType=\"foreground\"/>" +
              $"<action content=\"{Escape(UI.Strings.ShowInFolder)}\" arguments=\"{Escape("folder|" + filePath)}\" activationType=\"foreground\"/></actions>";
        return $"<toast{launch}><visual><binding template=\"ToastGeneric\"><text>{Escape(title)}</text><text>{Escape(body)}</text></binding></visual>{actions}</toast>";
    }

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;

    private void OnActivated(ToastNotification sender, object args)
    {
        try
        {
            if (args is not ToastActivatedEventArgs activated)
            {
                return;
            }
            var separator = activated.Arguments.IndexOf('|');
            if (separator < 0)
            {
                return;
            }
            var action = activated.Arguments[..separator];
            var path = activated.Arguments[(separator + 1)..];
            if (action == "folder" || !File.Exists(path))
            {
                ShowInFolder(path);
            }
            else
            {
                OpenFile(path);
            }
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error("Toast activation failed", exception);
        }
    }

    private static void ExtractIcon(string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var source = typeof(Toasts).Assembly.GetManifestResourceStream("ClipDropper.Assets.app-512.png")
            ?? throw new FileNotFoundException("app-512.png resource missing");
        using var target = File.Create(destination);
        source.CopyTo(target);
    }

    private static void Launch(ProcessStartInfo info)
    {
        try
        {
            Process.Start(info)?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Instance.Warn($"Could not open {info.FileName} {info.Arguments}", exception);
        }
    }
}
