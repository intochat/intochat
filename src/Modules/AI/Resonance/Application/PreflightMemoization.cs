using System.Diagnostics.CodeAnalysis;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

public readonly record struct PreflightMemoizationKey(string ConversationId, string Query);

public sealed class PreflightMemoization
{
    private readonly Lock _gate = new();
    private readonly Dictionary<PreflightMemoizationKey, Entry> _entries = [];
    private PreparedCognitiveTurn? _lastTurn;
    private int _executionCount;

    public int ExecutionCount => Volatile.Read(ref _executionCount);

    public bool TryGetMemoizedTurn([NotNullWhen(true)] out PreparedCognitiveTurn? prepared)
    {
        lock (_gate)
        {
            prepared = _lastTurn;
            return prepared is not null;
        }
    }

    public bool TryGetMemoizedTurn(PreflightMemoizationKey key, [NotNullWhen(true)] out PreparedCognitiveTurn? prepared)
    {
        var normalized = Normalize(key);
        lock (_gate)
        {
            if (_entries.TryGetValue(normalized, out var entry) && !entry.Invalidated && entry.Value is { } hit)
            {
                prepared = hit;
                return true;
            }
        }

        prepared = null;
        return false;
    }

    public void MemoizeTurn(PreparedCognitiveTurn prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        var key = Normalize(new PreflightMemoizationKey(string.Empty, prepared.Query));
        lock (_gate)
        {
            var entry = GetOrCreateEntryLocked(key);
            entry.Value = prepared;
            entry.Invalidated = false;
            _lastTurn = prepared;
        }

        _ = Interlocked.Increment(ref _executionCount);
    }

    public async Task<PreparedCognitiveTurn> GetOrExecuteAsync(
        PreflightMemoizationKey key,
        Func<CancellationToken, Task<PreparedCognitiveTurn>> factory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(factory);
        var normalized = Normalize(key);
        if (TryFastHit(normalized, out var entry, out var hit)) { return hit; }

        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!entry.Invalidated && entry.Value is { } cached) { return cached; }
            var computed = await factory(ct).ConfigureAwait(false);
            StoreResult(normalized, entry, computed);
            return computed;
        }
        finally { _ = entry.Gate.Release(); }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values)
            {
                entry.Value = null;
                entry.Invalidated = true;
            }

            _entries.Clear();
            _lastTurn = null;
        }
    }

    private bool TryFastHit(PreflightMemoizationKey key, out Entry entry, [NotNullWhen(true)] out PreparedCognitiveTurn? hit)
    {
        lock (_gate)
        {
            entry = GetOrCreateEntryLocked(key);
            if (!entry.Invalidated && entry.Value is { } cached)
            {
                _lastTurn = cached;
                hit = cached;
                return true;
            }
        }

        hit = null;
        return false;
    }

    private void StoreResult(PreflightMemoizationKey key, Entry entry, PreparedCognitiveTurn computed)
    {
        lock (_gate)
        {
            if (!entry.Invalidated)
            {
                entry.Value = computed;
                _lastTurn = computed;
                _entries[key] = entry;
            }
        }

        _ = Interlocked.Increment(ref _executionCount);
    }

    private Entry GetOrCreateEntryLocked(PreflightMemoizationKey key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            entry = new Entry();
            _entries[key] = entry;
        }

        return entry;
    }

    private static PreflightMemoizationKey Normalize(PreflightMemoizationKey key)
        => new(key.ConversationId?.Trim() ?? string.Empty, key.Query?.Trim() ?? string.Empty);

    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public PreparedCognitiveTurn? Value;
        public bool Invalidated;
    }
}
