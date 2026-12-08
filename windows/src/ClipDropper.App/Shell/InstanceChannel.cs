using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using ClipDropper.App.Platform;

namespace ClipDropper.App.Shell;

internal sealed class InstanceChannel : IDisposable
{
    private static readonly string PipeName = "ClipDropper.v2." + WindowsIdentity.GetCurrent().User!.Value;
    private readonly CancellationTokenSource _stop = new();
    private Task _loop = Task.CompletedTask;

    public event Action<IReadOnlyList<string>>? CommandReceived;

    public static bool TrySend(IReadOnlyList<string> arguments)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(1500);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false));
            foreach (var argument in arguments)
            {
                writer.WriteLine(argument);
            }
            return true;
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException)
        {
            AppLog.Instance.Warn("Could not reach the running instance", exception);
            return false;
        }
    }

    public void Start() => _loop = Task.Run(ListenAsync);

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 0, 0, CurrentUserOnlySecurity());
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                var lines = new List<string>();
                while (lines.Count < 512 && await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false) is { } line)
                {
                    lines.Add(line);
                }
                CommandReceived?.Invoke(lines);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException exception)
            {
                AppLog.Instance.Warn("Instance pipe reset", exception);
            }
        }
    }

    private static PipeSecurity CurrentUserOnlySecurity()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        return security;
    }
}
