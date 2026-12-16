using System.IO.Pipes;
using System.Text;

namespace Snipnova.Infrastructure.Ipc;

/// <summary>
/// Guarantees one running instance per user and forwards the command line of later launches to it.
/// The server waits on a pipe, so it costs nothing while idle.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private readonly string _pipeName;
    private readonly string _mutexName;
    private readonly CancellationTokenSource _cts = new();
    private Mutex? _mutex;

    public SingleInstanceService(string? name = null)
    {
        name ??= $"snipnova-{Environment.UserName}";
        if (OperatingSystem.IsWindows())
        {
            // One instance per logon session: every session has its own desktop, clipboard and tray.
            _mutexName = $@"Local\{name}";
            _pipeName = $"{name}-{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
        }
        else
        {
            // Unnamed-scope mutexes are per terminal session on Unix, so a launch from a compositor key binding
            // would not see an instance started by the desktop's autostart. The global scope is still per user
            // because the name contains the user name.
            _mutexName = $@"Global\{name}";
            _pipeName = name;
        }
    }

    /// <summary>Returns true when this process is the first instance. The claim is held until <see cref="Dispose"/>.</summary>
    public bool TryBecomePrimary()
    {
        if (_mutex is not null) return true;
        var mutex = new Mutex(initiallyOwned: true, _mutexName, out var createdNew);
        if (createdNew)
        {
            _mutex = mutex;
            return true;
        }

        mutex.Dispose();
        return false;
    }

    /// <summary>Raised on a background thread with the arguments of a second launch.</summary>
    public event Action<string[]>? ArgumentsReceived;

    /// <summary>Tries to hand the arguments to a running instance. Returns false when there is none.</summary>
    public bool TrySendToRunningInstance(string[] args, int timeoutMs = 400)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeoutMs);
            var payload = Encoding.UTF8.GetBytes(string.Join('\n', args));
            client.Write(payload);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void StartListening() => _ = Task.Run(ListenAsync);

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _mutex?.Dispose();
        _mutex = null;
    }

    private async Task ListenAsync()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                using var reader = new StreamReader(server, Encoding.UTF8);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(2));
                var text = await reader.ReadToEndAsync(limit.Token).ConfigureAwait(false);
                ArgumentsReceived?.Invoke(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
