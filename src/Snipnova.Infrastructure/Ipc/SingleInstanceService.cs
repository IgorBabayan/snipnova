using System.IO.Pipes;
using System.Text;

namespace Snipnova.Infrastructure.Ipc;

/// <summary>
/// Guarantees one running instance per user and forwards the command line of later launches to it.
/// The server waits on a pipe, so it costs nothing while idle.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private readonly string _name;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private IDisposable? _claim;

    public SingleInstanceService(string? name = null)
    {
        _name = name ?? $"snipnova-{Environment.UserName}";
        // Windows: one instance per logon session, since every session has its own desktop, clipboard and tray.
        // Linux: one per user, so a launch from a compositor key binding finds the instance that the desktop's
        // autostart started in another terminal session.
        _pipeName = OperatingSystem.IsWindows() ? $"{_name}-{System.Diagnostics.Process.GetCurrentProcess().SessionId}" : _name;
    }

    /// <summary>
    /// The file whose lock is the claim outside Windows. It is left behind on purpose: the lock ends with the
    /// process, even one that crashed, and deleting the file would let two later starts lock different files.
    /// </summary>
    public static string LockFilePath(string name) => Path.Combine(Path.GetTempPath(), name + ".lock");

    /// <summary>Returns true when this process is the first instance. The claim is held until <see cref="Dispose"/>.</summary>
    public bool TryBecomePrimary()
    {
        if (_claim is not null) return true;

        if (OperatingSystem.IsWindows())
        {
            var mutex = new Mutex(initiallyOwned: true, $@"Local\{_name}", out var createdNew);
            if (createdNew) _claim = mutex;
            else mutex.Dispose();
            return createdNew;
        }

        // Not a named mutex: outside Windows the natively compiled application only sees those inside its own
        // process, so every launch would take itself for the first. A file opened without sharing is locked
        // with flock, which holds between processes however they were compiled.
        try
        {
            _claim = new FileStream(LockFilePath(_name), new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                BufferSize = 0,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            });
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
        _claim?.Dispose();
        _claim = null;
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
