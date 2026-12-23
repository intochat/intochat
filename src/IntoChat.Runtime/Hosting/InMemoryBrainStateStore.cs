using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.State;

namespace IntoChat.Runtime.Hosting;

internal sealed class InMemoryBrainStateStore : IBrainStateStore, IBrainJournalMetadataStore
{
    private readonly ConcurrentDictionary<(string Brain, string Store, string Owner, string Name), StoredStateRecord> _records = new();
    private readonly ConcurrentDictionary<(string Brain, string Type, string Key), List<byte[]>> _wal = new();
    private readonly ConcurrentDictionary<string, List<(string Name, byte[] Payload)>> _keyRings = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, BrainJournalMetadataRecord> _journalMeta = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public ValueTask<StoredStateRecord?> ReadRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_records.TryGetValue((brain.Value, storeName, ownerKey, stateName), out var rec) ? rec : null);
    }

    public ValueTask<BrainRecordStamp> WriteRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        ReadOnlyMemory<byte> payload,
        string? stateType,
        BrainRecordStamp expected,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = (brain.Value, storeName, ownerKey, stateName);
        lock (_gate)
        {
            _ = _records.TryGetValue(key, out var existing);
            if (expected.Exists && existing is null) { throw new InvalidOperationException("Expected state record to exist."); }
            if (expected.Version > 0 && existing is not null && existing.Version != expected.Version)
            {
                throw new InvalidOperationException("State record version mismatch.");
            }

            var nextVer = (existing?.Version ?? 0L) + 1L;
            var stamp = new BrainRecordStamp(true, nextVer, $"v{nextVer}");
            _records[key] = new StoredStateRecord(payload.ToArray(), nextVer, stateType, stamp);
            return ValueTask.FromResult(stamp);
        }
    }

    public ValueTask<BrainRecordStamp> ClearRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        BrainRecordStamp expected,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = expected;
        _ = _records.TryRemove((brain.Value, storeName, ownerKey, stateName), out _);
        return ValueTask.FromResult(new BrainRecordStamp(false, 0, null));
    }

    public ValueTask AppendWalSegmentAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> segmentBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var list = _wal.GetOrAdd((brain.Value, grainType, grainKey), static _ => []);
        lock (_gate) { list.Add(segmentBytes.ToArray()); }
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        byte[][] snapshot;
        lock (_gate)
        {
            snapshot = _wal.TryGetValue((brain.Value, grainType, grainKey), out var list) ? [.. list] : [];
        }

        await Task.CompletedTask;
        foreach (var item in snapshot) { yield return item; }
    }

    public ValueTask ReplaceWalSnapshotAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> compactedSnapshot, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate) { _wal[(brain.Value, grainType, grainKey)] = [compactedSnapshot.ToArray()]; }
        return ValueTask.CompletedTask;
    }

    public ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<(string Name, byte[] Payload)> items = _keyRings.TryGetValue(scope, out var list) ? [.. list] : [];
            return ValueTask.FromResult(items);
        }
    }

    public ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var list = _keyRings.GetOrAdd(scope, static _ => []);
        lock (_gate) { list.Add((friendlyName, payload.ToArray())); }
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(
        string rawKey,
        string formatKey,
        IReadOnlyDictionary<string, string>? metadata,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var record = new BrainJournalMetadataRecord(formatKey, Guid.NewGuid().ToString("N"), metadata ?? new Dictionary<string, string>());
        return ValueTask.FromResult(_journalMeta.TryAdd(rawKey, record));
    }

    public ValueTask<BrainJournalMetadataRecord?> GetJournalMetadataAsync(string rawKey, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_journalMeta.TryGetValue(rawKey, out var record) ? record : null);
    }

    public ValueTask<BrainJournalMetadataRecord?> UpdateJournalMetadataAsync(
        string rawKey,
        IReadOnlyDictionary<string, string>? set = null,
        IEnumerable<string>? remove = null,
        string? expectedETag = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_journalMeta.TryGetValue(rawKey, out var existing)) { return ValueTask.FromResult<BrainJournalMetadataRecord?>(null); }
            if (expectedETag is not null && !string.Equals(existing.ETag, expectedETag, StringComparison.Ordinal))
            {
                return ValueTask.FromResult<BrainJournalMetadataRecord?>(null);
            }

            var updated = new Dictionary<string, string>(existing.Properties, StringComparer.Ordinal);
            if (remove is not null) { foreach (var k in remove) { _ = updated.Remove(k); } }
            if (set is not null) { foreach (var kv in set) { updated[kv.Key] = kv.Value; } }
            var next = existing with { ETag = Guid.NewGuid().ToString("N"), Properties = updated };
            _journalMeta[rawKey] = next;
            return ValueTask.FromResult<BrainJournalMetadataRecord?>(next);
        }
    }

    public ValueTask DeleteJournalAsync(string rawKey, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _journalMeta.TryRemove(rawKey, out _);
        return ValueTask.CompletedTask;
    }
}
