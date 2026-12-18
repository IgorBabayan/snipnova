using System.IO.Pipes;
using System.Text;

namespace Snipnova.Infrastructure.Ipc;

/// <summary>
/// Guarantees one running instance per user and forwards the command line of later launches to it.
/// The server waits on a pipe, so it costs nothing while idle. It is started before the user interface, which
/// can take seconds on a busy machine; what arrives before anyone handles it is kept until a handler is added.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private readonly string _name;
    private readonly string _pipeName;
    /// <summary>Launches kept until the first handler is added; more than this many are not waiting for anything.</summary>
    private const int PendingLimit = 16;

    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private readonly Queue<string[]> _pending = new();
    private Action<string[]>? _received;
    private IDisposable? _claim;
    private int _listening;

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

    /// <summary>
    /// Raised on a background thread with the arguments of a second launch. Launches that arrived before the first
    /// handler was added are handed to it as it is added, on the thread that adds it.
    /// </summary>
    public event Action<string[]>? ArgumentsReceived
    {
        add
        {
            if (value is null) return;
            string[][] pending;
            lock (_gate)
            {
                _received += value;
                pending = [.. _pending];
                _pending.Clear();
            }

            foreach (var args in pending) value(args);
        }
        remove
        {
            lock (_gate) _received -= value;
        }
    }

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

    /// <summary>Starts the server once; later calls do nothing.</summary>
    public void StartListening()
    {
        if (Interlocked.Exchange(ref _listening, 1) == 0) _ = Task.Run(ListenAsync);
    }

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
        NamedPipeServerStream? waiting = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream? connected = null;
                try
                {
                    waiting ??= CreateServer();
                    await waiting.WaitForConnectionAsync(token).ConfigureAwait(false);
                    // The next instance waits before this one is closed. On Unix the instances share one listening
                    // socket that closes with the last of them, and a launch that connected in between would be
                    // dropped after it had been told that its arguments were delivered.
                    (connected, waiting) = (waiting, CreateServer());

                    using var reader = new StreamReader(connected, Encoding.UTF8, leaveOpen: true);
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(TimeSpan.FromSeconds(2));
                    var text = await reader.ReadToEndAsync(limit.Token).ConfigureAwait(false);
                    Deliver(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // Whatever failed, it failed for this one launch: a server that stopped here would leave every
                    // later launch reporting that Snipnova does not respond, until it is restarted.
                    if (ex is not (IOException or OperationCanceledException or UnauthorizedAccessException))
                        Console.Error.WriteLine($"[single instance] {ex.GetType().Name}: {ex.Message}");
                    if (connected is null)
                    {
                        // The waiting instance itself failed; the next round starts with a new one.
                        waiting?.Dispose();
                        waiting = null;
                    }

                    await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    if (connected is not null) await connected.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            waiting?.Dispose();
        }
    }

    // Two instances: the one that is read and the one that already waits for the next launch.
    private NamedPipeServerStream CreateServer() => new(
        _pipeName, PipeDirection.In, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private void Deliver(string[] args)
    {
        Action<string[]>? handler;
        lock (_gate)
        {
            handler = _received;
            if (handler is null)
            {
                if (_pending.Count == PendingLimit) _pending.Dequeue();
                _pending.Enqueue(args);
                return;
            }
        }

        handler(args);
    }
}
