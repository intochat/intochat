using System.Collections.Concurrent;
using DigitalBrain.Kernel;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal readonly record struct RecordStamp(bool Exists, long Version, string? ETag);

internal readonly record struct LoadedBrainRecord(bool Exists, byte[] Bytes, long Version, string? StateType, RecordStamp Stamp)
{
    public StoredNeuronRecord? ToStoredOrNull()
        => Exists ? new StoredNeuronRecord { Bytes = Bytes, Version = Version, StateType = StateType } : null;
}

internal sealed partial class SealingBrainRecordStore(
    OrleansBrainCoordinator coordinator,
    BrainId brain,
    Action<string, RecordWrite>? onRecordCommitted = null)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RecordStamp> _stamps = new(StringComparer.Ordinal);

    public BrainId Brain => brain;

    public async Task<LoadedBrainRecord> ReadAsync(string ownerGrainId, string stateName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cacheKey = CacheKey(ownerGrainId, stateName);
        var gate = GetGate(cacheKey);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = coordinator.ResolveBackingStore(brain.Value);
            var key = await coordinator.TryGetEncryptionKeyAsync(brain.Value, store, ct).ConfigureAwait(false);
            var loaded = await ReadUncheckedAsync(store, key, ownerGrainId, stateName).ConfigureAwait(false);
            _stamps[cacheKey] = loaded.Stamp;
            return loaded;
        }
        finally { gate.Release(); }
    }

    public async Task<RecordStamp> WriteWithStampAsync(
        string ownerGrainId, string stateName, StateChange change, ReadOnlyMemory<byte> plaintext, string? stateType, RecordStamp? knownStamp, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cacheKey = CacheKey(ownerGrainId, stateName);
        var gate = GetGate(cacheKey);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = coordinator.ResolveBackingStore(brain.Value);
            var key = await coordinator.TryGetEncryptionKeyAsync(brain.Value, store, ct).ConfigureAwait(false);
            var current = await ResolveWriteStampAsync(store, key, ownerGrainId, stateName, cacheKey, knownStamp).ConfigureAwait(false);
            var write = new RecordWrite(stateName, change, plaintext, current.Exists ? current.Version : null, stateType);
            var next = await PersistCoreAsync(store, key, ownerGrainId, write, current).ConfigureAwait(false);
            _stamps[cacheKey] = next;
            onRecordCommitted?.Invoke(ownerGrainId, write);
            return next;
        }
        finally { gate.Release(); }
    }

    public async Task<RecordStamp> WriteExpectedVersionAsync(string ownerGrainId, RecordWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ct.ThrowIfCancellationRequested();
        var cacheKey = CacheKey(ownerGrainId, write.Name);
        var gate = GetGate(cacheKey);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = coordinator.ResolveBackingStore(brain.Value);
            var key = await coordinator.TryGetEncryptionKeyAsync(brain.Value, store, ct).ConfigureAwait(false);
            var current = await EnsureExpectedVersionAsync(store, key, ownerGrainId, write, cacheKey).ConfigureAwait(false);
            var next = await PersistCoreAsync(store, key, ownerGrainId, write, current).ConfigureAwait(false);
            _stamps[cacheKey] = next;
            onRecordCommitted?.Invoke(ownerGrainId, write);
            return next;
        }
        finally { gate.Release(); }
    }

    public async Task ValidateExpectedVersionAsync(string ownerGrainId, RecordWrite write, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        var cacheKey = CacheKey(ownerGrainId, write.Name);
        var gate = GetGate(cacheKey);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = coordinator.ResolveBackingStore(brain.Value);
            var key = await coordinator.TryGetEncryptionKeyAsync(brain.Value, store, ct).ConfigureAwait(false);
            _ = await EnsureExpectedVersionAsync(store, key, ownerGrainId, write, cacheKey).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    internal async Task<LoadedBrainRecord> MigrateEmbeddedRecordAsync(IGrainStorage store, byte[]? key, string ownerGrainId, PersistedNeuronRecord legacy)
    {
        var cacheKey = CacheKey(ownerGrainId, legacy.Name);
        var loaded = await ReadUncheckedAsync(store, key, ownerGrainId, legacy.Name).ConfigureAwait(false);
        if (loaded.Exists && loaded.Version >= legacy.Version)
        {
            _stamps[cacheKey] = loaded.Stamp;
            return loaded;
        }

        var write = new RecordWrite(legacy.Name, StateChange.Write, legacy.Bytes, Expected: null, legacy.StateType);
        var stamp = await PersistCoreAsync(store, key, ownerGrainId, write, loaded.Stamp, explicitVersion: Math.Max(1, legacy.Version)).ConfigureAwait(false);
        _stamps[cacheKey] = stamp;
        return new LoadedBrainRecord(true, legacy.Bytes, stamp.Version, legacy.StateType, stamp);
    }

    internal void ResetCachedStamps() => _stamps.Clear();
}
