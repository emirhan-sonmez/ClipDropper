using System.Runtime.InteropServices;

namespace ClipDropper.App.Platform;

internal static class AppPaths
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    public static string DataRoot { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipDropper");

    public static string Logs { get; } = Path.Combine(DataRoot, "logs");

    public static string TempRoot { get; } = Path.Combine(Path.GetTempPath(), "ClipDropper");

    public static string OutgoingTemp { get; } = Path.Combine(TempRoot, "out");

    public static string IncomingText { get; } = Path.Combine(TempRoot, "in");

    public static string ExecutablePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static string DefaultReceiveFolder => Path.Combine(DownloadsFolder(), "ClipDropper");

    public static string DownloadsFolder()
    {
        if (SHGetKnownFolderPath(DownloadsFolderId, 0, IntPtr.Zero, out var pointer) == 0)
        {
            try
            {
                var path = Marshal.PtrToStringUni(pointer);
                if (!string.IsNullOrEmpty(path))
                {
                    return path;
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(pointer);
            }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    public static void CleanTemp()
    {
        foreach (var folder in new[] { OutgoingTemp, IncomingText })
        {
            if (Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder))
                {
                    TryDelete(file);
                }
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Instance.Warn($"Could not delete temp file {path}", exception);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid folderId, uint flags, IntPtr token, out IntPtr path);
}
