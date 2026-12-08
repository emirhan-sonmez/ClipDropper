namespace ClipDropper.Core.Protocol;

public static class Fragmenter
{
    public const byte MoreFlag = 0x01;
    public const byte LastFlag = 0x00;
    public const int MaxMessageSize = 65536;
    public const int MinimumAttMtu = 23;
    public const int MaxAttPayload = 512;

    public static int ChunkSizeForMtu(int attMtu)
    {
        var mtu = Math.Max(attMtu, MinimumAttMtu);
        return Math.Min(mtu - 3, MaxAttPayload) - 1;
    }

    public static int FragmentCount(int messageLength, int chunkSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(chunkSize, 1);
        return messageLength == 0 ? 1 : (messageLength + chunkSize - 1) / chunkSize;
    }

    public static int WriteFragment(ReadOnlySpan<byte> message, int index, int chunkSize, Span<byte> destination)
    {
        var count = FragmentCount(message.Length, chunkSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
        var start = index * chunkSize;
        var length = Math.Min(chunkSize, message.Length - start);
        destination[0] = index < count - 1 ? MoreFlag : LastFlag;
        message.Slice(start, length).CopyTo(destination[1..]);
        return length + 1;
    }

    public static List<byte[]> Split(ReadOnlySpan<byte> message, int chunkSize)
    {
        var count = FragmentCount(message.Length, chunkSize);
        var fragments = new List<byte[]>(count);
        Span<byte> scratch = new byte[chunkSize + 1];
        for (var i = 0; i < count; i++)
        {
            var written = WriteFragment(message, i, chunkSize, scratch);
            fragments.Add(scratch[..written].ToArray());
        }
        return fragments;
    }
}
