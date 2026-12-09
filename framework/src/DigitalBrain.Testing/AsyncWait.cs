using Polly;
using Polly.Retry;
using Polly.Timeout;
using static Awaitility.Awaitility;

namespace DigitalBrain.Testing;

/// <summary>
/// Bounded asynchronous &amp; synchronous condition waiters backed by <see cref="Polly"/> (<c>Polly.Core</c>) for async
/// resilience/polling and <c>Awaitility.NET</c> for synchronous predicate DSLs.
/// </summary>
public static class AsyncWait
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(15);

    /// <summary>Synchronous Awaitility.NET wait when no <paramref name="beforeCheck"/> async hook is needed.</summary>
    public static Task EventuallyAsync(
        Func<bool> predicate,
        TimeSpan? timeout = null,
        string? message = null,
        Func<Task>? beforeCheck = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        if (beforeCheck is null && !ct.CanBeCanceled)
        {
            var limit = timeout ?? DefaultTimeout;
            try
            {
                Await()
                    .AtMost(limit)
                    .PollInterval(DefaultPollInterval)
                    .PollInSameThread()
                    .Until(predicate);
                return Task.CompletedTask;
            }
            catch (TimeoutException ex) when (message is not null)
            {
                throw new TimeoutException(message, ex);
            }
        }

        return EventuallyAsync(() => Task.FromResult(predicate()), timeout, message, beforeCheck, ct);
    }

    /// <summary>Polly.Core resilience pipeline wait for async predicates.</summary>
    public static async Task EventuallyAsync(
        Func<Task<bool>> predicate,
        TimeSpan? timeout = null,
        string? message = null,
        Func<Task>? beforeCheck = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        await ForValueAsync(predicate, static ok => ok, timeout, message, beforeCheck, ct).ConfigureAwait(false);
    }

    /// <summary>Polly.Core resilience pipeline wait that samples <paramref name="producer"/> until <paramref name="predicate"/> holds.</summary>
    public static async Task<T> ForValueAsync<T>(
        Func<Task<T>> producer,
        Func<T, bool> predicate,
        TimeSpan? timeout = null,
        string? message = null,
        Func<Task>? beforeCheck = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(predicate);
        var limit = timeout ?? DefaultTimeout;
        T? last = default;

        var pipeline = new ResiliencePipelineBuilder<T>()
            .AddTimeout(limit)
            .AddRetry(new RetryStrategyOptions<T>
            {
                ShouldHandle = new PredicateBuilder<T>().HandleResult(value => !predicate(value)),
                Delay = DefaultPollInterval,
                BackoffType = DelayBackoffType.Constant,
                MaxRetryAttempts = int.MaxValue,
            })
            .Build();

        try
        {
            return await pipeline.ExecuteAsync(async _ =>
            {
                if (beforeCheck is not null)
                {
                    await beforeCheck().ConfigureAwait(false);
                }

                last = await producer().ConfigureAwait(false);
                return last;
            }, ct).ConfigureAwait(false);
        }
        catch (TimeoutRejectedException ex)
        {
            throw new TimeoutException(
                message ?? $"Expected value state was not reached within {limit.TotalSeconds:F1}s (last: {last}).",
                ex);
        }
    }

    /// <summary>Awaits cancellation of <paramref name="ct"/> without fixed finite sleeps (propagating <see cref="OperationCanceledException"/>).</summary>
    public static Task UntilCancelledAsync(CancellationToken ct)
        => Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, ct);
}
