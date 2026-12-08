using ClipDropper.App.Platform;
using ClipDropper.App.Shell;
using ClipDropper.App.UI;

namespace ClipDropper.App;

internal static class Program
{
    private const string MutexName = @"Local\ClipDropper.v2";

    [STAThread]
    private static int Main(string[] args)
    {
        var command = StartupCommand.Parse(args);
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            return InstanceChannel.TrySend(command.ToMessage()) ? 0 : 1;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Instance.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Instance.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        Application.ThreadException += (_, e) => AppLog.Instance.Error("UI thread exception", e.Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001
        Application.SetDefaultFont(Theme.Body());
        AppLog.Instance.Info($"ClipDropper {Application.ProductVersion} starting");
        try
        {
            using var app = new TrayApp(command);
            Application.Run(app);
        }
        finally
        {
            AppLog.Instance.Info("ClipDropper stopped");
            AppLog.Instance.Dispose();
        }
        return 0;
    }
}

internal sealed record StartupCommand(bool Background, bool Pair, IReadOnlyList<string> Paths)
{
    public static StartupCommand Parse(string[] args)
    {
        var background = false;
        var pair = false;
        var paths = new List<string>();
        foreach (var arg in args)
        {
            switch (arg)
            {
                case "--background":
                    background = true;
                    break;
                case "--pair":
                    pair = true;
                    break;
                case "--send":
                    break;
                default:
                    if (!arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        paths.Add(arg);
                    }
                    break;
            }
        }
        return new StartupCommand(background, pair, paths);
    }

    public static StartupCommand FromMessage(IReadOnlyList<string> lines) => Parse([.. lines]);

    public IReadOnlyList<string> ToMessage()
    {
        var lines = new List<string>();
        if (Pair)
        {
            lines.Add("--pair");
        }
        if (Paths.Count > 0)
        {
            lines.Add("--send");
            lines.AddRange(Paths.Select(Path.GetFullPath));
        }
        if (lines.Count == 0 && !Background)
        {
            lines.Add("--show");
        }
        return lines;
    }
}
