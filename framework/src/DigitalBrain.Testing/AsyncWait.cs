namespace DigitalBrain.Testing;

public static class AsyncWait
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(15);

    public static Task EventuallyAsync(
        Func<bool> predicate,
        TimeSpan? timeout = null,
        string? message = null,
        Func<Task>? beforeCheck = null,
        TimeProvider? timeProvider = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return EventuallyAsync(() => Task.FromResult(predicate()), timeout, message, beforeCheck, timeProvider, ct);
    }

    public static async Task EventuallyAsync(
        Func<Task<bool>> predicate,
        TimeSpan? timeout = null,
        string? message = null,
        Func<Task>? beforeCheck = null,
        TimeProvider? timeProvider = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        await ForValueAsync(predicate, static ok => ok, timeout, message, beforeCheck, timeProvider, ct).ConfigureAwait(false);
    }

    public static async Task<T> ForValueAsync<T>(
        Func<Task<T>> producer,
        Func<T, bool> predicate,
        TimeSpan? timeout = null,
        string? message = null,
        Func<Task>? beforeCheck = null,
        TimeProvider? timeProvider = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(predicate);

        var tp = timeProvider ?? TimeProvider.System;
        var limit = timeout ?? DefaultTimeout;
        var deadline = limit > TimeSpan.Zero ? limit : TimeSpan.Zero;
        using var timeoutCts = new CancellationTokenSource(deadline, tp);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        using var timer = new PeriodicTimer(DefaultPollInterval, tp);
        return await PollUntilAsync(producer, predicate, beforeCheck, timer, timeoutCts, limit, message, linked.Token, ct).ConfigureAwait(false);
    }

    public static Task UntilCancelledAsync(CancellationToken ct)
        => Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);

    private static async Task<T> PollUntilAsync<T>(
        Func<Task<T>> producer,
        Func<T, bool> predicate,
        Func<Task>? beforeCheck,
        PeriodicTimer timer,
        CancellationTokenSource timeoutCts,
        TimeSpan limit,
        string? message,
        CancellationToken linkedToken,
        CancellationToken callerToken)
    {
        T? last = default;
        try
        {
            do
            {
                if (beforeCheck is not null) { await beforeCheck().ConfigureAwait(false); }
                last = await producer().ConfigureAwait(false);
                if (predicate(last)) { return last; }
            }
            while (await timer.WaitForNextTickAsync(linkedToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested && !callerToken.IsCancellationRequested)
        {
            throw new TimeoutException(message ?? $"Expected value state was not reached within {limit.TotalSeconds:F1}s (last: {last}).", ex);
        }

        throw new TimeoutException(message ?? $"Expected value state was not reached within {limit.TotalSeconds:F1}s (last: {last}).");
    }
}
