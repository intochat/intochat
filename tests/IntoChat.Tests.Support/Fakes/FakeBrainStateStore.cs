using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using IntoChat.State;

namespace IntoChat.Tests.Support.Fakes;

public sealed class FakeBrainStateStore : IBrainStateStore
{
    private readonly ConcurrentDictionary<(string Brain, string Store, string Owner, string State), StoredStateRecord> _records = new();
    private readonly ConcurrentDictionary<(string Brain, string Key), List<byte[]>> _wal = new();
    private readonly ConcurrentDictionary<string, List<(string Name, byte[] Payload)>> _keyRing = new(StringComparer.Ordinal);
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
            var nextVer = (_records.TryGetValue(key, out var existing) ? existing.Version : 0) + 1;
            var stamp = new BrainRecordStamp(true, nextVer, $"v{nextVer}");
            _records[key] = new StoredStateRecord(payload.ToArray(), nextVer, stateType, stamp);
            return ValueTask.FromResult(stamp);
        }
    }

    public ValueTask<BrainRecordStamp> ClearRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, BrainRecordStamp expected, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = (brain.Value ?? "system", storeName, ownerKey, stateName);
        _ = _records.TryRemove(key, out _);
        return ValueTask.FromResult(new BrainRecordStamp(false, 0, null));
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

    public ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate) { return ValueTask.FromResult<IReadOnlyList<(string Name, byte[] Payload)>>(_keyRing.TryGetValue(scope, out var list) ? [.. list] : []); }
    }

    public ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var list = _keyRing.GetOrAdd(scope, static _ => []);
            list.Add((friendlyName ?? string.Empty, payload.ToArray()));
        }
        return ValueTask.CompletedTask;
    }
}
