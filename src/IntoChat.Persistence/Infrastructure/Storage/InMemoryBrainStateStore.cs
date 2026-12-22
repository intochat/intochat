using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using IntoChat.Host.Storage;
using IntoChat.State;

namespace IntoChat.Modules.Infrastructure.Storage;

public sealed class InMemoryBrainStateStore : IBrainStateStore, ISyncKeyRingStore, IBrainJournalMetadataStore
{
    private readonly ConcurrentDictionary<(string Brain, string Store, string Owner, string State), StoredStateRecord> _records = new();
    private readonly ConcurrentDictionary<(string Brain, string Key), List<byte[]>> _wal = new();
    private readonly ConcurrentDictionary<string, List<(string Name, byte[] Payload)>> _keyRing = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, BrainJournalMetadataRecord> _journalMeta = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public ValueTask<StoredStateRecord?> ReadRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = (brain.Value ?? "system", storeName, ownerKey, stateName);
        return ValueTask.FromResult(_records.TryGetValue(key, out var rec) ? rec : null);
    }

    public ValueTask<BrainRecordStamp> WriteRecordAsync(
        BrainId brain, string storeName, string ownerKey, string stateName, ReadOnlyMemory<byte> payload, string? stateType, BrainRecordStamp expected, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = (brain.Value ?? "system", storeName, ownerKey, stateName);
        lock (_gate)
        {
            var current = _records.TryGetValue(key, out var existing) ? existing.Stamp : new BrainRecordStamp(false, 0, null);
            SqlStateStoreHelpers.ValidateOptimisticStamp(ownerKey, stateName, current, expected);
            var (nextVer, nextEtag) = SqlStateStoreHelpers.NextStamp(current);
            var stamp = new BrainRecordStamp(true, nextVer, nextEtag);
            _records[key] = new StoredStateRecord(payload.ToArray(), nextVer, stateType, stamp);
            return ValueTask.FromResult(stamp);
        }
    }

    public ValueTask<BrainRecordStamp> ClearRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, BrainRecordStamp expected, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = (brain.Value ?? "system", storeName, ownerKey, stateName);
        lock (_gate)
        {
            var current = _records.TryGetValue(key, out var existing) ? existing.Stamp : new BrainRecordStamp(false, 0, null);
            if (expected.Exists || expected.ETag is not null) { SqlStateStoreHelpers.ValidateOptimisticStamp(ownerKey, stateName, current, expected); }
            _ = _records.TryRemove(key, out _);
            return ValueTask.FromResult(new BrainRecordStamp(false, 0, null));
        }
    }

    public ValueTask AppendWalSegmentAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> segmentBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (segmentBytes.IsEmpty) { return ValueTask.CompletedTask; }
        lock (_gate)
        {
            var list = _wal.GetOrAdd((brain.Value ?? "system", $"{grainType}/{grainKey}"), static _ => []);
            list.Add(segmentBytes.ToArray());
        }
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(
        BrainId brain, string grainType, string grainKey, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        byte[][] snapshot;
        lock (_gate)
        {
            snapshot = _wal.TryGetValue((brain.Value ?? "system", $"{grainType}/{grainKey}"), out var list) ? [.. list] : [];
        }
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var seg in snapshot) { yield return seg; }
    }

    public ValueTask ReplaceWalSnapshotAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> compactedSnapshot, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var key = (brain.Value ?? "system", $"{grainType}/{grainKey}");
            _wal[key] = compactedSnapshot.IsEmpty ? [] : [compactedSnapshot.ToArray()];
        }
        return ValueTask.CompletedTask;
    }

    public IReadOnlyList<(string Name, byte[] Payload)> ReadKeyRingSync(string scope)
    {
        lock (_gate) { return _keyRing.TryGetValue(scope, out var list) ? [.. list] : []; }
    }

    public void WriteKeyRingEntrySync(string scope, string friendlyName, ReadOnlyMemory<byte> payload)
    {
        lock (_gate)
        {
            var list = _keyRing.GetOrAdd(scope, static _ => []);
            list.Add((friendlyName ?? string.Empty, payload.ToArray()));
        }
    }

    public ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
        => ValueTask.FromResult(ReadKeyRingSync(scope));

    public ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        WriteKeyRingEntrySync(scope, friendlyName, payload);
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(string rawKey, string formatKey, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var props = metadata is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(metadata, StringComparer.Ordinal);
        return ValueTask.FromResult(_journalMeta.TryAdd(rawKey, new BrainJournalMetadataRecord(formatKey ?? string.Empty, Guid.NewGuid().ToString("N"), props)));
    }

    public ValueTask<BrainJournalMetadataRecord?> GetJournalMetadataAsync(string rawKey, CancellationToken ct = default)
        => ValueTask.FromResult(_journalMeta.TryGetValue(rawKey, out var rec) ? rec : null);

    public ValueTask<BrainJournalMetadataRecord?> UpdateJournalMetadataAsync(
        string rawKey, IReadOnlyDictionary<string, string>? set = null, IEnumerable<string>? remove = null, string? expectedETag = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_journalMeta.TryGetValue(rawKey, out var current)) { return ValueTask.FromResult<BrainJournalMetadataRecord?>(null); }
            if (!string.IsNullOrEmpty(expectedETag) && !string.Equals(current.ETag, expectedETag, StringComparison.Ordinal)) { return ValueTask.FromResult<BrainJournalMetadataRecord?>(null); }
            var next = new Dictionary<string, string>(current.Properties, StringComparer.Ordinal);
            if (remove is not null) { foreach (var k in remove) { _ = next.Remove(k); } }
            if (set is not null) { foreach (var (k, v) in set) { next[k] = v; } }
            var updated = new BrainJournalMetadataRecord(current.FormatKey, Guid.NewGuid().ToString("N"), next);
            _journalMeta[rawKey] = updated;
            return ValueTask.FromResult<BrainJournalMetadataRecord?>(updated);
        }
    }

    public ValueTask DeleteJournalAsync(string rawKey, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = _journalMeta.TryRemove(rawKey, out _);
        lock (_gate)
        {
            foreach (var key in _wal.Keys.Where(k => string.Equals(k.Key, $"/{rawKey}", StringComparison.Ordinal)).ToArray())
            {
                _ = _wal.TryRemove(key, out _);
            }
        }
        return ValueTask.CompletedTask;
    }
}
