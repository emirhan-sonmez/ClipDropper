using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ClipDropper.Core.Protocol;

namespace ClipDropper.App.Platform;

internal abstract record ClipboardItem;

internal sealed record ClipboardText(string Text) : ClipboardItem;

internal sealed record ClipboardImage(string PngPath) : ClipboardItem;

internal static class ClipboardAccess
{
    private const int Attempts = 5;
    private const int RetryDelayMilliseconds = 40;
    private static readonly string[] PrivacyFormats = ["ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore"];

    public static ClipboardItem? Read()
    {
        return Retry<ClipboardItem>(() =>
        {
            var data = Clipboard.GetDataObject();
            if (data is null || IsPrivate(data))
            {
                return null;
            }
            if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                return data.GetData(DataFormats.UnicodeText) is string { Length: > 0 } text ? new ClipboardText(text) : null;
            }
            if (data.GetDataPresent(DataFormats.FileDrop))
            {
                return null;
            }
            return ReadImage(data);
        });
    }

    public static void SetText(string text) => Retry(() =>
    {
        Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), copy: true, retryTimes: 1, retryDelay: 0);
        return true;
    });

    public static void SetImage(string path)
    {
        using var file = File.OpenRead(path);
        using var loaded = Image.FromStream(file);
        using var bitmap = new Bitmap(loaded);
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        Retry(() =>
        {
            var data = new DataObject();
            data.SetData(DataFormats.Bitmap, true, bitmap);
            data.SetData("PNG", false, new MemoryStream(png.ToArray()));
            Clipboard.SetDataObject(data, copy: true, retryTimes: 1, retryDelay: 0);
            return true;
        });
    }

    private static bool IsPrivate(IDataObject data)
    {
        if (PrivacyFormats.Any(data.GetDataPresent))
        {
            return true;
        }
        return data.GetData("CanIncludeInClipboardHistory") is MemoryStream stream && stream.Length >= 4 && BitConverter.ToInt32(stream.ToArray(), 0) == 0;
    }

    private static ClipboardImage? ReadImage(IDataObject data)
    {
        Directory.CreateDirectory(AppPaths.OutgoingTemp);
        var path = Path.Combine(AppPaths.OutgoingTemp, BlobIds.New() + ".png");
        if (data.GetData("PNG") is MemoryStream png && png.Length > 0)
        {
            using var target = File.Create(path);
            png.Position = 0;
            png.CopyTo(target);
            return new ClipboardImage(path);
        }
        if (data.GetData(DataFormats.Bitmap, true) is Image image)
        {
            using (image)
            {
                image.Save(path, ImageFormat.Png);
            }
            return new ClipboardImage(path);
        }
        return null;
    }

    private static T? Retry<T>(Func<T?> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (ExternalException exception) when (attempt < Attempts)
            {
                AppLog.Instance.Info($"Clipboard busy (attempt {attempt}): {exception.Message}");
                Thread.Sleep(RetryDelayMilliseconds);
            }
        }
    }
}
