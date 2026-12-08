using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Blobs;

public sealed record ReceivedBlob(Offer Offer, string Path);

public static class BlobNaming
{
    public static string FileNameFor(Offer offer, DateTimeOffset now)
    {
        var fallback = $"ClipDropper {now.ToLocalTime():yyyy-MM-dd HH.mm.ss}{SafeFileName.ExtensionForMime(offer.Mime)}";
        return SafeFileName.Sanitize(offer.Name, fallback);
    }
}
