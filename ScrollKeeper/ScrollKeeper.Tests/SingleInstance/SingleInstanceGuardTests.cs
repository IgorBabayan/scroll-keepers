using ScrollKeeper.Services.SingleInstance;
using ScrollKeeper.Tests.Support;

namespace ScrollKeeper.Tests.SingleInstance;

public sealed class SingleInstanceGuardTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly TempDirectory _temp = new();
    private readonly string _lockFile;

    /// <summary>Unique per test, so tests never talk to a real ScrollKeeper or to each other.</summary>
    private readonly string _pipeName = "ScrollKeeper.Tests." + Guid.NewGuid().ToString("N")[..12];

    public SingleInstanceGuardTests() => _lockFile = Path.Combine(_temp.Path, "nested", "instance.lock");

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void TryAcquire_FirstInstance_GetsLockAndCreatesFolder()
    {
        using var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName);

        Assert.NotNull(guard);
        Assert.True(File.Exists(_lockFile));
    }

    [Fact]
    public void TryAcquire_WhileLockIsHeld_ReturnsNull()
    {
        using var first = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName);

        Assert.NotNull(first);
        Assert.Null(SingleInstanceGuard.TryAcquire(_lockFile, _pipeName));
    }

    [Fact]
    public void TryAcquire_AfterDispose_LockIsFreeAgain()
    {
        SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!.Dispose();

        using var second = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName);

        Assert.NotNull(second);
    }

    [Fact]
    public void TrySignalRunningInstance_NoListener_ReturnsFalse()
    {
        Assert.False(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task TrySignalRunningInstance_Listening_RaisesActivation()
    {
        using var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        guard.StartListening(() => activated.TrySetResult());

        Assert.True(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, Wait));
        await activated.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task StartListening_HandlesRepeatedRequests()
    {
        using var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        var count = 0;
        var twice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        guard.StartListening(() =>
        {
            if (Interlocked.Increment(ref count) == 2)
                twice.TrySetResult();
        });

        Assert.True(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, Wait));
        Assert.True(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, Wait));

        await twice.Task.WaitAsync(Wait);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task StartListening_CallbackThrows_KeepsListening()
    {
        using var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        var calls = 0;
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        guard.StartListening(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("boom");
            second.TrySetResult();
        });

        Assert.True(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, Wait));
        Assert.True(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, Wait));

        await second.Task.WaitAsync(Wait);
    }

    [Fact]
    public void StartListening_Twice_Throws()
    {
        using var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        guard.StartListening(() => { });

        Assert.True(guard.IsListening);
        Assert.Throws<InvalidOperationException>(() => guard.StartListening(() => { }));
    }

    [Fact]
    public void StartListening_AfterDispose_Throws()
    {
        var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        guard.Dispose();

        Assert.Throws<ObjectDisposedException>(() => guard.StartListening(() => { }));
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        var guard = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        guard.StartListening(() => { });

        guard.Dispose();
        guard.Dispose(); // idempotent

        Assert.False(guard.IsListening);
        Assert.False(SingleInstanceGuard.TrySignalRunningInstance(_pipeName, TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void AcquireOrActivate_NoRunningInstance_ReturnsGuard()
    {
        using var guard = SingleInstanceGuard.AcquireOrActivate(_lockFile, _pipeName, TimeSpan.Zero);

        Assert.NotNull(guard);
    }

    [Fact]
    public async Task AcquireOrActivate_RunningInstance_ActivatesItAndReturnsNull()
    {
        using var running = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        running.StartListening(() => activated.TrySetResult());

        var second = SingleInstanceGuard.AcquireOrActivate(_lockFile, _pipeName, Wait);

        Assert.Null(second);
        await activated.Task.WaitAsync(Wait);
    }

    [Fact]
    public void AcquireOrActivate_LockHeldWithoutListener_GivesUpAfterRetryWindow()
    {
        using var starting = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;

        var second = SingleInstanceGuard.AcquireOrActivate(_lockFile, _pipeName, TimeSpan.FromMilliseconds(300));

        Assert.Null(second);
    }

    [Fact]
    public async Task AcquireOrActivate_PreviousInstanceExiting_TakesOverOnceReleased()
    {
        // E.g. restarting into an update: the old process still holds the lock for a moment but no longer listens.
        var exiting = SingleInstanceGuard.TryAcquire(_lockFile, _pipeName)!;
        var release = Task.Run(async () =>
        {
            await Task.Delay(300);
            exiting.Dispose();
        });

        using var next = SingleInstanceGuard.AcquireOrActivate(_lockFile, _pipeName, Wait);
        await release;

        Assert.NotNull(next);
    }

    [Fact]
    public void CreatePipeName_IsStableShortAndPerUser()
    {
        var name = SingleInstanceGuard.CreatePipeName("igor");

        Assert.Equal(name, SingleInstanceGuard.CreatePipeName("IGOR"));
        Assert.NotEqual(name, SingleInstanceGuard.CreatePipeName("someone-else"));
        Assert.StartsWith("ScrollKeeper.", name);
        Assert.True(name.Length <= 32, name);
    }

    [Fact]
    public void DefaultPipeName_IsForCurrentUser()
    {
        Assert.StartsWith("ScrollKeeper.", SingleInstanceGuard.DefaultPipeName);
    }
}
