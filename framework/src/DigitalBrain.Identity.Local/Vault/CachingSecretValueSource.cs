using System.Collections.Concurrent;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;

namespace DigitalBrain.Identity.Local.Vault;

public sealed class CachingSecretValueSource : ISecretValueSource
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    private readonly Func<string, CancellationToken, ValueTask<IReadOnlyList<string>>> _loader;
    private readonly ICallerAmbient _callers;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly Func<Caller, bool>? _extraAppCheck;
    private readonly ConcurrentDictionary<string, CachedValues> _cache = new(StringComparer.Ordinal);

    public CachingSecretValueSource(
        Func<string, CancellationToken, ValueTask<IReadOnlyList<string>>> loader,
        ICallerAmbient callers,
        TimeProvider? clock = null,
        TimeSpan? ttl = null,
        Func<Caller, bool>? extraAppCheck = null)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(callers);
        var resolvedTtl = ttl ?? DefaultTtl;
        if (resolvedTtl <= TimeSpan.Zero) { throw new ArgumentOutOfRangeException(nameof(ttl), "Redaction cache TTL must be positive."); }
        _loader = loader;
        _callers = callers;
        _clock = clock ?? TimeProvider.System;
        _ttl = resolvedTtl;
        _extraAppCheck = extraAppCheck;
    }

    public async ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken)
    {
        if (_callers.Current is not { } caller) { return []; }
        if (VaultPolicy.IsAppCaller(caller) || (_extraAppCheck is not null && _extraAppCheck(caller)))
        {
            throw new UnauthorizedAccessException("Zero-token auth enforcement: sandbox and app principals cannot read raw vault secret values directly.");
        }
        if (VaultPolicy.RedactionOwner(caller) is not { } owner) { return []; }
        var now = _clock.GetUtcNow();
        if (_cache.TryGetValue(owner, out var cached) && now < cached.ExpiresAt) { return cached.Values; }
        var normalized = Normalize(await _loader(owner, cancellationToken).ConfigureAwait(false));
        _cache[owner] = new CachedValues(normalized, now + _ttl);
        return normalized;
    }

    public void NotifySet(string owner, string value)
    {
        if (string.IsNullOrWhiteSpace(owner)) { return; }
        if (value is not { Length: >= SecretRedactor.MinimumLength }) { _cache.TryRemove(owner, out _); return; }
        var now = _clock.GetUtcNow();
        _cache.AddOrUpdate(
            owner,
            _ => new CachedValues([], DateTimeOffset.MinValue),
            (_, existing) => MergeWarmEntry(existing, value, now, _ttl));
    }

    public void NotifyRemove(string owner) { if (!string.IsNullOrWhiteSpace(owner)) { _cache.TryRemove(owner, out _); } }
    public void Invalidate(string owner) => NotifyRemove(owner);
    public void Clear() => _cache.Clear();

    private static CachedValues MergeWarmEntry(CachedValues existing, string value, DateTimeOffset now, TimeSpan ttl)
    {
        if (now >= existing.ExpiresAt) { return new CachedValues([], DateTimeOffset.MinValue); }
        if (existing.Values.Contains(value, StringComparer.Ordinal)) { return new CachedValues(existing.Values, now + ttl); }
        var updated = new List<string>(existing.Values.Count + 1);
        updated.AddRange(existing.Values);
        updated.Add(value);
        updated.Sort((left, right) => right.Length.CompareTo(left.Length));
        return new CachedValues(updated, now + ttl);
    }

    private static List<string> Normalize(IReadOnlyList<string> raw)
    {
        if (raw.Count == 0) { return []; }
        var filtered = new List<string>(raw.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in raw)
        {
            if (value is { Length: >= SecretRedactor.MinimumLength } && seen.Add(value)) { filtered.Add(value); }
        }
        filtered.Sort((left, right) => right.Length.CompareTo(left.Length));
        return filtered;
    }

    private sealed record CachedValues(IReadOnlyList<string> Values, DateTimeOffset ExpiresAt);
}
