using System.IO.Compression;
using ClipDropper.App.Platform;
using ClipDropper.App.UI;
using ClipDropper.Core.Blobs;
using ClipDropper.Core.Protocol;

namespace ClipDropper.App;

internal sealed partial class TrayApp
{
    private static readonly Dictionary<string, string> MimeByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".heic"] = "image/heic",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".pdf"] = "application/pdf",
        [".txt"] = "text/plain",
        [".zip"] = "application/zip",
        [".mp4"] = "video/mp4",
        [".mov"] = "video/quicktime",
        [".mp3"] = "audio/mpeg",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    };

    private void SendPaths(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            _ = SendPathAsync(path);
        }
    }

    private async Task SendPathAsync(string path)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        try
        {
            using var transfer = _hub.BeginTransfer();
            var isFolder = Directory.Exists(path);
            var source = isFolder ? await ZipFolderAsync(path).ConfigureAwait(false) : path;
            var fileName = isFolder ? name + ".zip" : name;
            var mime = MimeByExtension.GetValueOrDefault(Path.GetExtension(fileName), "application/octet-stream");
            await _hub.SendFileAsync(source, BlobKinds.File, fileName, mime, ownsFile: isFolder).ConfigureAwait(false);
            var connected = _hub.ConnectedDevices.Count > 0;
            await OnUiAsync(() =>
            {
                AddRecent("→ " + fileName, path);
                _toasts.Show(Strings.AppName, connected ? Strings.Sending(fileName) : Strings.QueuedUntilConnected(fileName));
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Instance.Error($"Sending {path} failed", exception);
            await OnUiAsync(() => _toasts.Show(Strings.AppName, Strings.SendFailed(name))).ConfigureAwait(false);
        }
    }

    private static Task<string> ZipFolderAsync(string folder) => Task.Run(() =>
    {
        Directory.CreateDirectory(AppPaths.OutgoingTemp);
        var zip = Path.Combine(AppPaths.OutgoingTemp, BlobIds.New() + ".zip");
        ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Fastest, includeBaseDirectory: true);
        return zip;
    });
}
