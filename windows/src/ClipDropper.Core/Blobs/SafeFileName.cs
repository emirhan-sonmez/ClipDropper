using System.Text;

namespace ClipDropper.Core.Blobs;

public static class SafeFileName
{
    public const int MaxLength = 180;
    private static readonly HashSet<string> ReservedStems = BuildReservedStems();
    private static readonly char[] InvalidCharacters = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    public static string Sanitize(string? name, string fallback)
    {
        var baseName = BaseName(name ?? string.Empty);
        var builder = new StringBuilder(baseName.Length);
        foreach (var c in baseName)
        {
            if (c < 32 || c == 127 || Array.IndexOf(InvalidCharacters, c) >= 0)
            {
                continue;
            }
            builder.Append(c);
        }
        var cleaned = builder.ToString().Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0 || cleaned.All(c => c == '.'))
        {
            cleaned = fallback;
        }
        if (IsReserved(cleaned))
        {
            cleaned = "_" + cleaned;
        }
        return Truncate(cleaned);
    }

    public static bool IsReserved(string name)
    {
        var dot = name.IndexOf('.');
        var stem = (dot >= 0 ? name[..dot] : name).TrimEnd(' ');
        return ReservedStems.Contains(stem);
    }

    public static string ExtensionForMime(string? mime) => mime?.Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/heic" => ".heic",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        "text/plain" => ".txt",
        "application/pdf" => ".pdf",
        "application/zip" => ".zip",
        _ => string.Empty,
    };

    private static string BaseName(string name)
    {
        var separator = name.LastIndexOfAny(['/', '\\']);
        return separator >= 0 ? name[(separator + 1)..] : name;
    }

    private static string Truncate(string name)
    {
        if (name.Length <= MaxLength)
        {
            return name;
        }
        var extension = Path.GetExtension(name);
        if (extension.Length > 16)
        {
            extension = string.Empty;
        }
        var stem = name[..(MaxLength - extension.Length)];
        if (char.IsHighSurrogate(stem[^1]))
        {
            stem = stem[..^1];
        }
        return stem.TrimEnd('.', ' ') + extension;
    }

    private static HashSet<string> BuildReservedStems()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };
        foreach (var digit in "123456789¹²³")
        {
            names.Add($"COM{digit}");
            names.Add($"LPT{digit}");
        }
        return names;
    }
}
