using ClipDropper.Core.Protocol;

namespace ClipDropper.Core.Session;

public interface ISessionTransport
{
    int ChunkSize { get; }

    ValueTask SendFragmentAsync(ReadOnlyMemory<byte> fragment, CancellationToken cancellationToken);

    void Disconnect();
}

public interface ISessionHandler
{
    Task OnAuthenticatedAsync(PeerSession session);

    Task OnInnerMessageAsync(PeerSession session, InnerType type, ReadOnlyMemory<byte> body);

    void OnClosed(PeerSession session, string reason);
}

public enum SessionState
{
    AwaitingHello,
    Challenged,
    Authenticated,
    Closed,
}
