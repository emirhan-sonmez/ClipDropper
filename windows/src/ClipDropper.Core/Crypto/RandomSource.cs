using System.Security.Cryptography;

namespace ClipDropper.Core.Crypto;

public interface IRandomSource
{
    void Fill(Span<byte> destination);
}

public sealed class SecureRandomSource : IRandomSource
{
    public static readonly SecureRandomSource Instance = new();

    public void Fill(Span<byte> destination) => RandomNumberGenerator.Fill(destination);
}

public static class RandomSourceExtensions
{
    public static byte[] Next(this IRandomSource source, int count)
    {
        var bytes = new byte[count];
        source.Fill(bytes);
        return bytes;
    }
}
