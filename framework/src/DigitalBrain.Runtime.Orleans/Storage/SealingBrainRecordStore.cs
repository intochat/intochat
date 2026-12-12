using System.Collections.Concurrent;
using DigitalBrain.Cryptography;
using DigitalBrain.Kernel;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

/// <summary>
/// Backing concurrency stamp for a single per-neuron record in <see cref="IGrainStorage"/>.
/// Holds the true storage <see cref="ETag"/> (for example Azure Blob HTTP ETag) and monotonic per-record <see cref="Version"/>.
/// </summary>
internal readonly record struct RecordStamp(bool Exists, long Version, string? ETag);

/// <summary>Loaded plaintext record plus its backing <see cref="RecordStamp"/>.</summary>
internal readonly record struct LoadedBrainRecord(bool Exists, byte[] Bytes, long Version, string? StateType, RecordStamp Stamp)
{
    public StoredNeuronRecord? ToStoredOrNull()
        => Exists ? new StoredNeuronRecord { Bytes = Bytes, Version = Version, StateType = StateType } : null;
}

/// <summary>
/// Per-brain AEAD-sealing repository over official Orleans <see cref="IGrainStorage"/> (<c>AzureBlobGrainStorage</c>,
/// <c>LocalFileGrainStorage</c>, or ephemeral <c>LocalMemoryGrainStorage</c>).
/// Stores zero neuron <c>byte[]</c> payloads in memory: active grains own their own <see cref="RecordStamp"/>,
/// while external callers (<see cref="IBrainJournal"/> / <see cref="IBrainJournalWriter"/>) use lightweight per-record
/// optimistic concurrency without touching the brain's signal outbox lock or sequence.
/// </summary>
internal sealed class SealingBrainRecordStore(
    OrleansBrainCoordinator coordinator,
    BrainId brain,
    Action<string, RecordWrite>? onRecordCommitted = null)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RecordStamp> _stamps = new(StringComparer.Ordinal);

    public BrainId Brain => brain;

    /// <summary>
    /// Reads a record directly from backing <see cref="IGrainStorage"/> and returns its unsealed bytes and live <see cref="RecordStamp"/>.
    /// </summary>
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
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Direct per-activation write using the grain's own <see cref="RecordStamp"/> (real Azure Blob ETag).
    /// Performs a single storage write with zero pre-read round-trip when the grain already holds a stamp from <see cref="ReadAsync"/>.
    /// </summary>
    public async Task<RecordStamp> WriteWithStampAsync(
        string ownerGrainId,
        string stateName,
        StateChange change,
        ReadOnlyMemory<byte> plaintext,
        string? stateType,
        RecordStamp? knownStamp,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cacheKey = CacheKey(ownerGrainId, stateName);
        var gate = GetGate(cacheKey);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = coordinator.ResolveBackingStore(brain.Value);
            var key = await coordinator.TryGetEncryptionKeyAsync(brain.Value, store, ct).ConfigureAwait(false);

            RecordStamp current;
            if (knownStamp is { } provided && (!provided.Exists || !string.IsNullOrEmpty(provided.ETag) || store is LocalMemoryGrainStorage))
            {
                // If the caller thinks the record does not exist (ETag == null), verify against _stamps or storage if unknown
                // so a deactivated/reactivated or previously failed activation never sends If-None-Match:* against an existing blob.
                if (!provided.Exists && _stamps.TryGetValue(cacheKey, out var tracked) && tracked.Exists)
                {
                    _stamps.TryRemove(cacheKey, out _);
                    throw new InconsistentStateException(
                        $"Record '{ownerGrainId}/{stateName}' already exists at version {tracked.Version}.",
                        tracked.ETag ?? string.Empty,
                        string.Empty);
                }
                current = provided;
            }
            else if (_stamps.TryGetValue(cacheKey, out var cached) && (!cached.Exists || !string.IsNullOrEmpty(cached.ETag)))
            {
                current = cached;
            }
            else
            {
                current = (await ReadUncheckedAsync(store, key, ownerGrainId, stateName).ConfigureAwait(false)).Stamp;
            }

            var write = new RecordWrite(stateName, change, plaintext, current.Exists ? current.Version : null, stateType);
            var next = await PersistCoreAsync(store, key, ownerGrainId, write, current).ConfigureAwait(false);
            _stamps[cacheKey] = next;
            onRecordCommitted?.Invoke(ownerGrainId, write);
            return next;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Version-checked write for <see cref="IBrainJournal"/> / <see cref="IBrainJournalWriter"/> / <see cref="OrleansClusterGrainStorage"/>.
    /// Validates <see cref="RecordWrite.Expected"/> against the record's stored version before writing with its true backing ETag.
    /// </summary>
    public async Task<RecordStamp> WriteExpectedVersionAsync(
        string ownerGrainId,
        RecordWrite write,
        CancellationToken ct = default)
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

            if (!_stamps.TryGetValue(cacheKey, out var current) || (current.Exists && string.IsNullOrEmpty(current.ETag)))
            {
                current = (await ReadUncheckedAsync(store, key, ownerGrainId, write.Name).ConfigureAwait(false)).Stamp;
                _stamps[cacheKey] = current;
            }

            long? storedVersion = current.Exists ? current.Version : null;
            if (storedVersion != write.Expected)
            {
                // Re-probe backing storage once in case an external writer updated or cleared the blob.
                current = (await ReadUncheckedAsync(store, key, ownerGrainId, write.Name).ConfigureAwait(false)).Stamp;
                _stamps[cacheKey] = current;
                storedVersion = current.Exists ? current.Version : null;
                if (storedVersion != write.Expected)
                {
                    throw new StaleVersionException(ownerGrainId, write.Name, storedVersion, write.Expected);
                }
            }

            var next = await PersistCoreAsync(store, key, ownerGrainId, write, current).ConfigureAwait(false);
            _stamps[cacheKey] = next;
            onRecordCommitted?.Invoke(ownerGrainId, write);
            return next;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Validates that <paramref name="write"/> matches the current stored version without mutating storage.</summary>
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
            if (!_stamps.TryGetValue(cacheKey, out var current) || (current.Exists && string.IsNullOrEmpty(current.ETag)))
            {
                current = (await ReadUncheckedAsync(store, key, ownerGrainId, write.Name).ConfigureAwait(false)).Stamp;
                _stamps[cacheKey] = current;
            }

            long? storedVersion = current.Exists ? current.Version : null;
            if (storedVersion != write.Expected)
            {
                current = (await ReadUncheckedAsync(store, key, ownerGrainId, write.Name).ConfigureAwait(false)).Stamp;
                _stamps[cacheKey] = current;
                storedVersion = current.Exists ? current.Version : null;
                if (storedVersion != write.Expected)
                {
                    throw new StaleVersionException(ownerGrainId, write.Name, storedVersion, write.Expected);
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Migrates a legacy outbox-embedded record into its dedicated per-neuron blob if not already newer in storage.</summary>
    internal async Task<LoadedBrainRecord> MigrateEmbeddedRecordAsync(
        IGrainStorage store,
        byte[]? key,
        string ownerGrainId,
        PersistedNeuronRecord legacy)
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

    private async Task<LoadedBrainRecord> ReadUncheckedAsync(
        IGrainStorage store,
        byte[]? key,
        string ownerGrainId,
        string stateName)
    {
        var grainId = ParseOrCreateGrainId(ownerGrainId);
        var probe = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
        await store.ReadStateAsync(StorageStateName(stateName), grainId, probe).ConfigureAwait(false);

        if (!probe.RecordExists || probe.State is null)
        {
            var missingStamp = new RecordStamp(false, 0, probe.ETag);
            return new LoadedBrainRecord(false, [], 0, null, missingStamp);
        }

        // Note: if an empty envelope blob physically exists in Azure Blob Storage (probe.RecordExists == true),
        // preserve its ETag so subsequent writes use If-Match instead of If-None-Match:* (avoiding HTTP 412).
        if (probe.State.Version == 0 && probe.State.Bytes.Length == 0)
        {
            var emptyBlobStamp = new RecordStamp(false, 0, probe.ETag);
            return new LoadedBrainRecord(false, [], 0, null, emptyBlobStamp);
        }

        var unsealed = OpenBytes(probe.State.Bytes, key, RecordAeadContext(brain.Value, grainId.ToString(), stateName));
        var version = probe.State.Version > 0 ? probe.State.Version : 1;
        var stamp = new RecordStamp(true, version, probe.ETag);
        return new LoadedBrainRecord(true, unsealed, version, probe.State.StateType, stamp);
    }

    private async Task<RecordStamp> PersistCoreAsync(
        IGrainStorage store,
        byte[]? key,
        string ownerGrainId,
        RecordWrite write,
        RecordStamp current,
        long? explicitVersion = null)
    {
        var cacheKey = CacheKey(ownerGrainId, write.Name);
        var grainId = ParseOrCreateGrainId(ownerGrainId);
        var storageName = StorageStateName(write.Name);

        if (write.Change == StateChange.Clear)
        {
            if (current.Exists || !string.IsNullOrEmpty(current.ETag))
            {
                var clearState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord())
                {
                    ETag = current.ETag,
                    RecordExists = true,
                };
                try
                {
                    await store.ClearStateAsync(storageName, grainId, clearState).ConfigureAwait(false);
                }
                catch (InconsistentStateException)
                {
                    _stamps.TryRemove(cacheKey, out _);
                    throw;
                }
            }
            return new RecordStamp(false, current.Version + 1, null);
        }

        var nextVersion = explicitVersion ?? (current.Version + 1);
        var plaintext = write.Bytes.ToArray();
        var storedBytes = SealBytes(plaintext, key, RecordAeadContext(brain.Value, grainId.ToString(), write.Name));
        var envelope = new StoredNeuronRecord
        {
            Bytes = storedBytes,
            Version = nextVersion,
            StateType = write.Type,
        };
        var writeState = new GrainState<StoredNeuronRecord>(envelope)
        {
            ETag = current.ETag,
            RecordExists = current.Exists || !string.IsNullOrEmpty(current.ETag),
        };

        try
        {
            await store.WriteStateAsync(storageName, grainId, writeState).ConfigureAwait(false);
            return new RecordStamp(true, nextVersion, writeState.ETag);
        }
        catch (InconsistentStateException)
        {
            _stamps.TryRemove(cacheKey, out _);
            throw;
        }
    }

    private SemaphoreSlim GetGate(string cacheKey)
        => _gates.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));

    internal static string GrainOwnerKey(NeuronId id) => $"neuron.host/{id}";

    internal static string CacheKey(string ownerGrainId, string stateName) => $"{ownerGrainId}|{stateName}";

    internal static string StorageStateName(string name) => $"db.{name}";

    internal static string RecordAeadContext(string brainId, string canonicalGrainId, string stateName)
        => $"brain-record|{brainId}|{canonicalGrainId}|{stateName}";

    internal static byte[] SealBytes(byte[] plaintext, byte[]? key, string context)
        => key is not null && plaintext.Length > 0 ? Aead.Seal(key, context, plaintext) : plaintext;

    internal static byte[] OpenBytes(byte[] stored, byte[]? key, string context)
        => key is not null && Aead.IsVersioned(stored) ? Aead.Open(key, context, stored) : stored;

    internal static GrainId ParseOrCreateGrainId(string raw)
    {
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash < raw.Length - 1)
        {
            var prefix = raw[..slash];
            if (prefix is "neuron" or "neuron.host" or "neuron.host.reentrant" or "neuron.host.stateless" or "neuron.host.durable" or "synapse.held" or "brain.journal")
            {
                return GrainId.Create(prefix, raw[(slash + 1)..]);
            }
        }
        return GrainId.Create("neuron.record", raw);
    }
}
