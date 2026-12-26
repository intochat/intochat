using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Http.Surface;

public sealed record ThrottleResult(bool Allowed, DateTimeOffset? RetryAt);

public interface IRequestThrottle
{
    ValueTask<ThrottleResult> HitAsync(string key, CancellationToken cancellationToken = default);
}

public sealed class IpThrottleFilter : IEndpointFilter
{
    private readonly IRequestThrottle? _throttle;
    private readonly PartitionedRateLimiter<HttpContext>? _limiter;
    private readonly TimeProvider _clock;

    [ActivatorUtilitiesConstructor]
    public IpThrottleFilter(IRequestThrottle throttle)
    {
        ArgumentNullException.ThrowIfNull(throttle);
        _throttle = throttle;
        _clock = TimeProvider.System;
    }

    public IpThrottleFilter(PartitionedRateLimiter<HttpContext> limiter, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(limiter);
        _limiter = limiter;
        _clock = clock ?? TimeProvider.System;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (_limiter is not null)
        {
            using var lease = await _limiter.AcquireAsync(context.HttpContext, 1, context.HttpContext.RequestAborted).ConfigureAwait(false);
            if (lease.IsAcquired) { return await next(context).ConfigureAwait(false); }
            var retryAt = lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? _clock.GetUtcNow() + retryAfter : (DateTimeOffset?)null;
            return HttpProblems.RateLimited(retryAt);
        }

        var prefix = IpPrefix.Truncate(context.HttpContext.Connection.RemoteIpAddress?.ToString());
        var hit = await _throttle!.HitAsync(prefix, context.HttpContext.RequestAborted).ConfigureAwait(false);
        return hit.Allowed ? await next(context).ConfigureAwait(false) : HttpProblems.RateLimited(hit.RetryAt);
    }
}

public sealed class SlidingWindowThrottle(int limit, TimeSpan window, TimeProvider clock) : IRequestThrottle, IDisposable
{
    private const int MaxKeys = 10_000;
    private readonly bool _useSystemLimiter = ReferenceEquals(clock, TimeProvider.System);
    private readonly ConcurrentDictionary<string, SlidingWindowRateLimiter> _limiters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Queue<DateTimeOffset> Hits, LinkedListNode<string> Node)> _hits = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();
    private readonly Lock _gate = new();

    public static PartitionedRateLimiter<HttpContext> CreatePartitionedLimiter(int limit, TimeSpan window)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(window, TimeSpan.Zero);
        return PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var prefix = IpPrefix.Truncate(context.Connection.RemoteIpAddress?.ToString());
            return RateLimitPartition.GetSlidingWindowLimiter(prefix, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = window,
                SegmentsPerWindow = 6,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
            });
        });
    }

    public async ValueTask<ThrottleResult> HitAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_useSystemLimiter)
        {
            var limiter = GetOrCreateLimiter(key);
            using var lease = await limiter.AcquireAsync(1, cancellationToken).ConfigureAwait(false);
            if (lease.IsAcquired) { return new ThrottleResult(true, null); }
            var retryAt = lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? clock.GetUtcNow() + retryAfter : clock.GetUtcNow() + window;
            return new ThrottleResult(false, retryAt);
        }

        return HitBoundedWindow(key);
    }

    public void Dispose()
    {
        foreach (var entry in _limiters.Values) { entry.Dispose(); }
        _limiters.Clear();
    }

    private SlidingWindowRateLimiter GetOrCreateLimiter(string key)
    {
        if (_limiters.Count >= MaxKeys && !_limiters.ContainsKey(key))
        {
            lock (_gate)
            {
                while (_order.First is { } oldest && _limiters.Count >= MaxKeys)
                {
                    _order.RemoveFirst();
                    if (_limiters.TryRemove(oldest.Value, out var evicted)) { evicted.Dispose(); }
                }
            }
        }
        return _limiters.GetOrAdd(key, k =>
        {
            lock (_gate) { _order.AddLast(k); }
            return new SlidingWindowRateLimiter(new SlidingWindowRateLimiterOptions { PermitLimit = limit, Window = window, SegmentsPerWindow = 6, QueueLimit = 0 });
        });
    }

    private ThrottleResult HitBoundedWindow(string key)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (!_hits.TryGetValue(key, out var entry))
            {
                if (_hits.Count >= MaxKeys) { PruneOrEvict(now); }
                var node = _order.AddLast(key);
                _hits[key] = entry = (new Queue<DateTimeOffset>(), node);
            }
            else
            {
                _order.Remove(entry.Node);
                _order.AddLast(entry.Node);
            }

            while (entry.Hits.Count > 0 && entry.Hits.Peek() <= now - window) { entry.Hits.Dequeue(); }
            if (entry.Hits.Count >= limit) { return new ThrottleResult(false, entry.Hits.Peek() + window); }
            entry.Hits.Enqueue(now);
            return new ThrottleResult(true, null);
        }
    }

    private void PruneOrEvict(DateTimeOffset now)
    {
        foreach (var (k, entry) in _hits.ToArray())
        {
            if (entry.Hits.Count == 0 || entry.Hits.Last() <= now - window)
            {
                _order.Remove(entry.Node);
                _hits.Remove(k);
            }
        }
        while (_hits.Count >= MaxKeys && _order.First is { } oldest)
        {
            _order.RemoveFirst();
            _hits.Remove(oldest.Value);
        }
    }
}
