using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ScrollKeeper.Services.SingleInstance;

/// <summary>
/// Keeps ScrollKeeper to one running instance per user.
/// <para>
/// The first instance holds an exclusive lock on a file (released by the OS even if the process crashes) and listens on
/// a per-user named pipe. A later instance cannot take the lock, so it sends an "activate" request through the pipe
/// and exits; the first instance then brings its main window to the front.
/// </para>
/// <para>
/// Cost for the running instance: one open file handle and one pending asynchronous pipe accept, no polling.
/// </para>
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    /// <summary>The only request sent through the pipe: "show the main window".</summary>
    internal const byte ActivateCommand = 0x01;

    /// <summary>How long one attempt to reach the running instance may take. A live listener answers in milliseconds.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How long a new instance keeps trying when the lock is held but nobody answers: the running instance is still
    /// starting (not listening yet) or is shutting down (e.g. restarting into an update).
    /// </summary>
    public static readonly TimeSpan DefaultRetryWindow = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(1);

    private readonly FileStream _lock;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _listener;
    private int _disposed;

    private SingleInstanceGuard(FileStream lockStream, string pipeName)
    {
        _lock = lockStream;
        _pipeName = pipeName;
    }

    /// <summary>Pipe name for the current user: other users on the same machine run their own instance.</summary>
    public static string DefaultPipeName { get; } = CreatePipeName(
        OperatingSystem.IsWindows() ? $@"{Environment.UserDomainName}\{Environment.UserName}" : Environment.UserName);

    /// <summary>Short, stable name (Unix socket paths are limited to ~104 characters, TMPDIR included).</summary>
    internal static string CreatePipeName(string userName)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(userName.ToUpperInvariant()));
        return "ScrollKeeper." + Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>Whether <see cref="StartListening"/> has been called and the guard is not disposed.</summary>
    public bool IsListening => _listener is { IsCompleted: false };

    /// <summary>
    /// Becomes the single instance, or hands over to the one already running.
    /// </summary>
    /// <returns>
    /// The guard to keep alive for the lifetime of the process, or <c>null</c> when another instance is running
    /// (it has been asked to show itself, or could not be reached) and this process should exit.
    /// </returns>
    public static SingleInstanceGuard? AcquireOrActivate(string lockFile, string pipeName, TimeSpan? retryWindow = null)
    {
        var window = Stopwatch.StartNew();
        var limit = retryWindow ?? DefaultRetryWindow;

        while (true)
        {
            if (TryAcquire(lockFile, pipeName) is { } guard)
                return guard;

            AllowRunningInstanceToComeForward();
            if (TrySignalRunningInstance(pipeName, ConnectTimeout))
                return null;

            if (window.Elapsed >= limit)
                return null;

            Thread.Sleep(RetryDelay);
        }
    }

    /// <summary>Takes the instance lock, or returns <c>null</c> if another process (or guard) holds it.</summary>
    public static SingleInstanceGuard? TryAcquire(string lockFile, string pipeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);

        if (Path.GetDirectoryName(lockFile) is { Length: > 0 } folder)
            Directory.CreateDirectory(folder);

        try
        {
            // FileShare.None: a sharing violation on Windows, an exclusive flock() on Linux and macOS.
            // The file itself is kept: deleting it would let two processes lock two different files.
            var stream = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 1, FileOptions.None);
            return new SingleInstanceGuard(stream, pipeName);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // Windows reports a file locked by another process this way in some cases.
            return null;
        }
    }

    /// <summary>Asks the running instance to show its main window.</summary>
    /// <returns><c>true</c> if the request was delivered.</returns>
    public static bool TrySignalRunningInstance(string pipeName, TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)Math.Max(1, timeout.TotalMilliseconds));
            client.WriteByte(ActivateCommand);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Starts accepting activation requests from later instances. <paramref name="onActivationRequested"/> runs on a
    /// thread-pool thread; marshal to the UI thread yourself.
    /// </summary>
    public void StartListening(Action onActivationRequested)
    {
        ArgumentNullException.ThrowIfNull(onActivationRequested);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (_listener is not null)
            throw new InvalidOperationException("Already listening.");

        _listener = Task.Run(() => ListenAsync(onActivationRequested, _cancellation.Token));
    }

    private async Task ListenAsync(Action onActivationRequested, CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        NamedPipeServerStream? next = null;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                NamedPipeServerStream? connected = null;
                try
                {
                    var server = next ?? CreateServer();
                    next = null;
                    connected = server;

                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                    // Open the next instance before handling this one, so a launch right after this one is queued
                    // instead of finding no pipe (on Unix closing the last instance removes the socket).
                    next = CreateServer();

                    using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    read.CancelAfter(ReadTimeout);
                    var count = await server.ReadAsync(buffer, read.Token).ConfigureAwait(false);

                    if (count == 1 && buffer[0] == ActivateCommand)
                        onActivationRequested();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (OperationCanceledException)
                {
                    // A client connected but sent nothing in time: ignore it and keep listening.
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Broken connection or the pipe could not be created right now; try again shortly.
                    Debug.WriteLine($"Single-instance pipe: {ex.Message}");
                    try
                    {
                        await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
                catch (Exception ex)
                {
                    // The callback failed: never let it stop the listener.
                    Debug.WriteLine($"Single-instance activation failed: {ex}");
                }
                finally
                {
                    if (connected is not null)
                        await connected.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (next is not null)
                await next.DisposeAsync().ConfigureAwait(false);
        }
    }

    // Two instances: the one being handled and the one already waiting for the next launch.
    private NamedPipeServerStream CreateServer() => new(_pipeName, PipeDirection.In, maxNumberOfServerInstances: 2,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    /// <summary>
    /// Windows only lets the foreground process give focus away: the new instance (just launched by the user, so in
    /// the foreground) allows the running one to activate its window.
    /// </summary>
    private static void AllowRunningInstanceToComeForward()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            AllowSetForegroundWindow(AsfwAny);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    private const int AsfwAny = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cancellation.Cancel();
        try
        {
            _listener?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
        }

        _cancellation.Dispose();
        _lock.Dispose();
    }
}
