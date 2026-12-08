using System.Globalization;
using System.Text;
using ClipDropper.Core.Diagnostics;

namespace ClipDropper.App.Platform;

internal sealed class AppLog : ILog, IDisposable
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int KeepDays = 7;
    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private DateOnly _day;
    private int _part;

    public static AppLog Instance { get; } = new();

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ').Append(message);
        if (exception is not null)
        {
            line.Append(Environment.NewLine).Append(exception);
        }
        lock (_gate)
        {
            try
            {
                EnsureWriter().WriteLine(line.ToString());
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.WriteLine($"ClipDropper log write failed: {failure.Message}; {line}");
            }
        }
    }

    private StreamWriter EnsureWriter()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_writer is not null && _day == today && _writer.BaseStream.Length < MaxFileBytes)
        {
            return _writer;
        }
        if (_day != today)
        {
            _part = 0;
        }
        else if (_writer is not null)
        {
            _part++;
        }
        _writer?.Dispose();
        _day = today;
        Directory.CreateDirectory(AppPaths.Logs);
        var suffix = _part == 0 ? string.Empty : $"-{_part}";
        var path = Path.Combine(AppPaths.Logs, $"clipdropper-{today:yyyyMMdd}{suffix}.log");
        _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
        PruneOldFiles(today);
        return _writer;
    }

    private static void PruneOldFiles(DateOnly today)
    {
        var cutoff = today.AddDays(-KeepDays).ToDateTime(TimeOnly.MinValue);
        foreach (var file in Directory.EnumerateFiles(AppPaths.Logs, "clipdropper-*.log"))
        {
            if (File.GetLastWriteTime(file) < cutoff)
            {
                File.Delete(file);
            }
        }
    }
}
