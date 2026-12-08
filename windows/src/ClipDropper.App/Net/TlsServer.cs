using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using ClipDropper.App.Platform;
using ClipDropper.Core.Http;

namespace ClipDropper.App.Net;

internal sealed class TlsServer : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private readonly SslStreamCertificateContext _certificate;
    private readonly IHttpBackend _backend;
    private readonly FailedAuthLimiter _authLimiter;
    private readonly ConnectionLimiter _connectionLimiter = new();
    private readonly HttpServerOptions _options = new();
    private readonly CancellationTokenSource _stop = new();
    private TcpListener? _listener;
    private Task _acceptLoop = Task.CompletedTask;

    public TlsServer(X509Certificate2 certificate, IHttpBackend backend, TimeProvider time)
    {
        _certificate = SslStreamCertificateContext.Create(certificate, additionalCertificates: null, offline: true);
        _backend = backend;
        _authLimiter = new FailedAuthLimiter(time);
    }

    public int Port { get; private set; }

    public int Start(int preferredPort)
    {
        _listener = Bind(preferredPort) ?? Bind(0) ?? throw new SocketException((int)SocketError.AddressNotAvailable);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
        AppLog.Instance.Info($"HTTPS listening on port {Port}");
        return Port;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        try
        {
            await _acceptLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            AppLog.Instance.Info("HTTPS listener stopped");
        }
        _stop.Dispose();
    }

    private static TcpListener? Bind(int port)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Server.ExclusiveAddressUse = true;
        try
        {
            listener.Start(32);
            return listener;
        }
        catch (SocketException exception)
        {
            AppLog.Instance.Warn($"Could not listen on port {port}", exception);
            return null;
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await _listener!.AcceptSocketAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException exception)
            {
                AppLog.Instance.Warn("Accept failed", exception);
                continue;
            }
            _ = Task.Run(() => ServeAsync(socket));
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        var remote = ((IPEndPoint)socket.RemoteEndPoint!).Address;
        using var lease = _connectionLimiter.TryAcquire(remote);
        if (lease is null)
        {
            socket.Dispose();
            return;
        }
        socket.NoDelay = true;
        try
        {
            await using var network = new NetworkStream(socket, ownsSocket: true);
            await using var tls = new SslStream(network, leaveInnerStreamOpen: false);
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                handshake.CancelAfter(HandshakeTimeout);
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificateContext = _certificate,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    ClientCertificateRequired = false,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                }, handshake.Token).ConfigureAwait(false);
            }
            using var connection = new HttpConnection(tls, remote, _backend, _authLimiter, _options, AppLog.Instance, _stop.Token);
            await connection.ServeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or AuthenticationException or OperationCanceledException or SocketException)
        {
            AppLog.Instance.Info($"Connection from {remote} ended: {exception.GetType().Name}");
        }
        catch (Exception exception)
        {
            AppLog.Instance.Error($"Connection from {remote} failed", exception);
        }
    }
}
