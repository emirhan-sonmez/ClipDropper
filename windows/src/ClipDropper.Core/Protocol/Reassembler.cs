using System.Buffers;

namespace ClipDropper.Core.Protocol;

public enum ReassemblyStatus
{
    Incomplete,
    Complete,
    ProtocolError,
}

public sealed class Reassembler : IDisposable
{
    private byte[]? _buffer;
    private int _length;

    public ReassemblyStatus Push(ReadOnlySpan<byte> fragment, out byte[] message)
    {
        message = [];
        if (fragment.IsEmpty || fragment[0] > Fragmenter.MoreFlag)
        {
            Reset();
            return ReassemblyStatus.ProtocolError;
        }
        var chunk = fragment[1..];
        var isLast = fragment[0] == Fragmenter.LastFlag;
        if (_length == 0 && isLast)
        {
            message = chunk.ToArray();
            return ReassemblyStatus.Complete;
        }
        if (_length + chunk.Length > Fragmenter.MaxMessageSize)
        {
            Reset();
            return ReassemblyStatus.ProtocolError;
        }
        EnsureCapacity(_length + chunk.Length);
        chunk.CopyTo(_buffer.AsSpan(_length));
        _length += chunk.Length;
        if (!isLast)
        {
            return ReassemblyStatus.Incomplete;
        }
        message = _buffer.AsSpan(0, _length).ToArray();
        Reset();
        return ReassemblyStatus.Complete;
    }

    public void Reset()
    {
        _length = 0;
        if (_buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = null;
        }
    }

    public void Dispose() => Reset();

    private void EnsureCapacity(int required)
    {
        if (_buffer is not null && _buffer.Length >= required)
        {
            return;
        }
        var next = ArrayPool<byte>.Shared.Rent(Math.Max(required, Math.Min(Fragmenter.MaxMessageSize, Math.Max(1024, required * 2))));
        if (_buffer is not null)
        {
            _buffer.AsSpan(0, _length).CopyTo(next);
            ArrayPool<byte>.Shared.Return(_buffer);
        }
        _buffer = next;
    }
}
