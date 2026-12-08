namespace ClipDropper.Core.Blobs;

public static class UniqueFile
{
    private const int MaxAttempts = 10000;

    public static string CandidateName(string fileName, int attempt)
    {
        if (attempt <= 1)
        {
            return fileName;
        }
        var extension = Path.GetExtension(fileName);
        var stem = fileName[..^extension.Length];
        if (stem.Length == 0)
        {
            return $"{fileName} ({attempt})";
        }
        return $"{stem} ({attempt}){extension}";
    }

    public static string MoveToUnique(string sourcePath, string folder, string fileName)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var candidate = Path.Combine(folder, CandidateName(fileName, attempt));
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                continue;
            }
            try
            {
                File.Move(sourcePath, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                continue;
            }
        }
        throw new IOException($"No free file name for {fileName} in {folder}");
    }
}
