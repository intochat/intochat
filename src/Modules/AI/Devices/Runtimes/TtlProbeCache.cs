using Microsoft.Extensions.Caching.Memory;

namespace IntoChat.OS.Modules.Devices.Runtimes;

internal sealed class TtlProbeCache<T> : IDisposable
{
    private sealed record CachedEntry(string Scope, T Value, long CapturedAt);

    private readonly IMemoryCache _cache;
    private readonly bool _ownsCache;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly string _key = $"probe:{Guid.NewGuid():N}";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public TtlProbeCache(TimeProvider clock, TimeSpan ttl, IMemoryCache? cache = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ttl = ttl;
        _ownsCache = cache is null;
        _cache = cache ?? new MemoryCache(new MemoryCacheOptions { SizeLimit = 64 });
    }

    public bool TryPeek(string scope, out T? value)
    {
        if (_cache.TryGetValue<CachedEntry>(_key, out var entry)
            && entry is not null
            && string.Equals(entry.Scope, scope, StringComparison.Ordinal)
            && _clock.GetElapsedTime(entry.CapturedAt) < _ttl)
        {
            value = entry.Value;
            return true;
        }

        value = default;
        return false;
    }

    public async Task<T> GetOrCreateAsync(string scope, Func<CancellationToken, Task<T>> factory, CancellationToken ct)
    {
        if (TryPeek(scope, out var hit))
        {
            return hit!;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (TryPeek(scope, out hit))
            {
                return hit!;
            }

            var created = await factory(ct).ConfigureAwait(false);
            var options = new MemoryCacheEntryOptions { Size = 1 };
            _cache.Set(_key, new CachedEntry(scope, created, _clock.GetTimestamp()), options);
            return created;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate() => _cache.Remove(_key);

    public void Dispose()
    {
        if (_ownsCache)
        {
            _cache.Dispose();
        }

        _gate.Dispose();
    }
}
