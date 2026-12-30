namespace IntoChat.Testing;

/// <summary>
/// Deterministic asynchronous signal barrier backed by <see cref="TaskCompletionSource"/>
/// for synchronizing Reqnroll steps and unit tests without <see cref="Task.Delay(int)"/> polling
/// or wall-clock <see cref="System.Diagnostics.Stopwatch"/> assertions.
/// </summary>
public sealed class TestSignalBarrier
{
    public static readonly TimeSpan DefaultDeadlockTimeout = TimeSpan.FromSeconds(5);

    private readonly TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsSignaled => _tcs.Task.IsCompleted;

    public void Signal() => _tcs.TrySetResult();

    public Task WaitAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        => _tcs.Task.WaitAsync(timeout ?? DefaultDeadlockTimeout, ct);
}

/// <summary>
/// Generic deterministic signal barrier that transfers a captured payload across async boundaries.
/// </summary>
public sealed class TestSignalBarrier<T>
{
    private readonly TaskCompletionSource<T> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsSignaled => _tcs.Task.IsCompleted;

    public void Signal(T value) => _tcs.TrySetResult(value);

    public Task<T> WaitAsync(TimeSpan? timeout = null, CancellationToken ct = default)
        => _tcs.Task.WaitAsync(timeout ?? TestSignalBarrier.DefaultDeadlockTimeout, ct);
}

/// <summary>
/// Reusable deterministic cancellation helpers for async tests and Reqnroll steps.
/// </summary>
public static class AsyncCancellationTestHelper
{
    /// <summary>
    /// Blocks deterministically without timers until <paramref name="ct"/> is cancelled,
    /// then completes in the canceled state.
    /// </summary>
    public static Task WaitForCancellationAsync(CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled(ct);
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ct.Register(
            static state =>
            {
                var (source, token) = ((TaskCompletionSource, CancellationToken))state!;
                source.TrySetCanceled(token);
            },
            (tcs, ct));

        _ = tcs.Task.ContinueWith(
            static (_, reg) => ((CancellationTokenRegistration)reg!).Dispose(),
            registration,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        return tcs.Task;
    }

    /// <summary>
    /// Awaits <paramref name="task"/> with a deadlock-safety timeout and returns <c>true</c>
    /// when it terminates via <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<bool> ExpectCancelledAsync(Task task, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        try
        {
            await task.WaitAsync(timeout ?? TestSignalBarrier.DefaultDeadlockTimeout).ConfigureAwait(false);
            return task.IsCanceled;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }
}
