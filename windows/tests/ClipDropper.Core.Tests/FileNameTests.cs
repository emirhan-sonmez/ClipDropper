using ClipDropper.Core.Blobs;

namespace ClipDropper.Core.Tests;

public sealed class FileNameTests
{
    [Theory]
    [InlineData("photo.jpg", "photo.jpg")]
    [InlineData("..\\..\\Windows\\evil.exe", "evil.exe")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Users\\x\\secret.txt", "secret.txt")]
    [InlineData("..", "fallback.bin")]
    [InlineData("...", "fallback.bin")]
    [InlineData("", "fallback.bin")]
    [InlineData("   ", "fallback.bin")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("COM1.log", "_COM1.log")]
    [InlineData("lpt9", "_lpt9")]
    [InlineData("CONSOLE.txt", "CONSOLE.txt")]
    [InlineData("a<b>c:d\"e|f?g*h.txt", "abcdefgh.txt")]
    [InlineData("name.txt.", "name.txt")]
    [InlineData("tab\tname.txt", "tabname.txt")]
    [InlineData("file:stream.txt", "filestream.txt")]
    [InlineData("Ekran görüntüsü 📸.png", "Ekran görüntüsü 📸.png")]
    public void SanitizesNames(string input, string expected) =>
        Assert.Equal(expected, SafeFileName.Sanitize(input, "fallback.bin"));

    [Fact]
    public void LongNamesKeepExtension()
    {
        var result = SafeFileName.Sanitize(new string('a', 400) + ".pdf", "x");
        Assert.True(result.Length <= SafeFileName.MaxLength);
        Assert.EndsWith(".pdf", result);
    }

    [Fact]
    public void ExistingFilesGetNumberedSuffix()
    {
        using var temp = new TempDirectory();
        var first = CreateSource(temp, "one");
        var second = CreateSource(temp, "two");
        var third = CreateSource(temp, "three");
        var folder = Path.Combine(temp.Path, "dest");
        Directory.CreateDirectory(folder);
        Assert.Equal(Path.Combine(folder, "report.pdf"), UniqueFile.MoveToUnique(first, folder, "report.pdf"));
        Assert.Equal(Path.Combine(folder, "report (2).pdf"), UniqueFile.MoveToUnique(second, folder, "report.pdf"));
        Assert.Equal(Path.Combine(folder, "report (3).pdf"), UniqueFile.MoveToUnique(third, folder, "report.pdf"));
        Assert.Equal("one", File.ReadAllText(Path.Combine(folder, "report.pdf")));
    }

    [Theory]
    [InlineData("notes", 2, "notes (2)")]
    [InlineData("archive.tar.gz", 3, "archive.tar (3).gz")]
    [InlineData(".hidden", 2, ".hidden (2)")]
    [InlineData("a.txt", 1, "a.txt")]
    public void CandidateNames(string name, int attempt, string expected) =>
        Assert.Equal(expected, UniqueFile.CandidateName(name, attempt));

    private static string CreateSource(TempDirectory temp, string content)
    {
        var path = Path.Combine(temp.Path, Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, content);
        return path;
    }
}
