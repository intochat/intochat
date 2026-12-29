using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Capabilities.Secrets;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Secrets;

namespace IntoChat.Host.Vault;

public sealed class CachingSecretValueSource : ISecretValueSource
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    private readonly Func<string, CancellationToken, ValueTask<IReadOnlyList<string>>> _loader;
    private readonly ICallerAmbient _callers;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly ConcurrentDictionary<string, CachedValues> _cache = new(StringComparer.Ordinal);

    public CachingSecretValueSource(
        Func<string, CancellationToken, ValueTask<IReadOnlyList<string>>> loader,
        ICallerAmbient callers,
        TimeProvider? clock = null,
        TimeSpan? ttl = null)
    {
        ArgumentNullException.ThrowIfNull(loader);
        ArgumentNullException.ThrowIfNull(callers);
        var resolvedTtl = ttl ?? DefaultTtl;
        if (resolvedTtl <= TimeSpan.Zero) { throw new ArgumentOutOfRangeException(nameof(ttl), "Redaction cache TTL must be positive."); }
        _loader = loader;
        _callers = callers;
        _clock = clock ?? TimeProvider.System;
        _ttl = resolvedTtl;
    }

    public async ValueTask<IReadOnlyList<string>> CurrentValues(CancellationToken cancellationToken)
    {
        if (_callers.Current is not { } caller) { return []; }
        if (VaultPolicy.IsAppCaller(caller))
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

    public void Invalidate(string owner) { if (!string.IsNullOrWhiteSpace(owner)) { _cache.TryRemove(owner, out _); } }
    public void Clear() => _cache.Clear();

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
