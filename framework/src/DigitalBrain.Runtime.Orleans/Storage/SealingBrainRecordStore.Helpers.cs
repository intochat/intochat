using DigitalBrain.Cryptography;
using DigitalBrain.Kernel;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed partial class SealingBrainRecordStore
{
    private async Task<RecordStamp> ResolveWriteStampAsync(
        IGrainStorage store, byte[]? key, string ownerGrainId, string stateName, string cacheKey, RecordStamp? knownStamp)
    {
        if (knownStamp is { } provided && (!provided.Exists || !string.IsNullOrEmpty(provided.ETag) || store is EphemeralGrainStorage))
        {
            if (!provided.Exists && _stamps.TryGetValue(cacheKey, out var tracked) && tracked.Exists)
            {
                _ = _stamps.TryRemove(cacheKey, out _);
                throw new InconsistentStateException($"Record '{ownerGrainId}/{stateName}' already exists at version {tracked.Version}.", tracked.ETag ?? string.Empty, string.Empty);
            }
            return provided;
        }

        if (_stamps.TryGetValue(cacheKey, out var cached) && (!cached.Exists || !string.IsNullOrEmpty(cached.ETag)))
        {
            return cached;
        }

        return (await ReadUncheckedAsync(store, key, ownerGrainId, stateName).ConfigureAwait(false)).Stamp;
    }

    private async Task<RecordStamp> EnsureExpectedVersionAsync(
        IGrainStorage store, byte[]? key, string ownerGrainId, RecordWrite write, string cacheKey)
    {
        if (!_stamps.TryGetValue(cacheKey, out var current) || (current.Exists && string.IsNullOrEmpty(current.ETag)))
        {
            current = (await ReadUncheckedAsync(store, key, ownerGrainId, write.Name).ConfigureAwait(false)).Stamp;
            _stamps[cacheKey] = current;
        }

        long? storedVersion = current.Exists ? current.Version : null;
        if (storedVersion == write.Expected)
        {
            return current;
        }

        current = (await ReadUncheckedAsync(store, key, ownerGrainId, write.Name).ConfigureAwait(false)).Stamp;
        _stamps[cacheKey] = current;
        storedVersion = current.Exists ? current.Version : null;
        return storedVersion == write.Expected
            ? current
            : throw new StaleVersionException(ownerGrainId, write.Name, storedVersion, write.Expected);
    }

    private async Task<LoadedBrainRecord> ReadUncheckedAsync(IGrainStorage store, byte[]? key, string ownerGrainId, string stateName)
    {
        var grainId = ParseOrCreateGrainId(ownerGrainId);
        var probe = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
        await store.ReadStateAsync(StorageStateName(stateName), grainId, probe).ConfigureAwait(false);
        if (!probe.RecordExists || probe.State is null || (probe.State.Version == 0 && probe.State.Bytes.Length == 0))
        {
            return new LoadedBrainRecord(false, [], 0, null, new RecordStamp(false, 0, probe.ETag));
        }

        var unsealed = OpenBytes(probe.State.Bytes, key, RecordAeadContext(brain.Value, grainId.ToString(), stateName));
        var version = probe.State.Version > 0 ? probe.State.Version : 1;
        return new LoadedBrainRecord(true, unsealed, version, probe.State.StateType, new RecordStamp(true, version, probe.ETag));
    }

    private async Task<RecordStamp> PersistCoreAsync(
        IGrainStorage store, byte[]? key, string ownerGrainId, RecordWrite write, RecordStamp current, long? explicitVersion = null)
    {
        var cacheKey = CacheKey(ownerGrainId, write.Name);
        var grainId = ParseOrCreateGrainId(ownerGrainId);
        var storageName = StorageStateName(write.Name);

        if (write.Change == StateChange.Clear) { return await ClearRecordAsync(store, cacheKey, grainId, storageName, current).ConfigureAwait(false); }
        var nextVersion = explicitVersion ?? (current.Version + 1);
        var storedBytes = SealBytes(write.Bytes.ToArray(), key, RecordAeadContext(brain.Value, grainId.ToString(), write.Name));
        var writeState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord { Bytes = storedBytes, Version = nextVersion, StateType = write.Type })
        {
            ETag = current.ETag,
            RecordExists = current.Exists || !string.IsNullOrEmpty(current.ETag),
        };
        try { await store.WriteStateAsync(storageName, grainId, writeState).ConfigureAwait(false); return new RecordStamp(true, nextVersion, writeState.ETag); }
        catch (InconsistentStateException) { _ = _stamps.TryRemove(cacheKey, out _); throw; }
    }

    private async Task<RecordStamp> ClearRecordAsync(IGrainStorage store, string cacheKey, GrainId grainId, string storageName, RecordStamp current)
    {
        if (current.Exists || !string.IsNullOrEmpty(current.ETag))
        {
            var clearState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord()) { ETag = current.ETag, RecordExists = true };
            try { await store.ClearStateAsync(storageName, grainId, clearState).ConfigureAwait(false); }
            catch (InconsistentStateException)
            {
                _ = _stamps.TryRemove(cacheKey, out _);
                throw;
            }
        }
        return new RecordStamp(false, current.Version + 1, null);
    }

    private SemaphoreSlim GetGate(string cacheKey) => _gates.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
    internal static string GrainOwnerKey(NeuronId id) => $"neuron.host/{id}";
    internal static string CacheKey(string ownerGrainId, string stateName) => $"{ownerGrainId}|{stateName}";
    internal static string StorageStateName(string name) => $"db.{name}";
    internal static string RecordAeadContext(string brainId, string canonicalGrainId, string stateName) => $"brain-record|{brainId}|{canonicalGrainId}|{stateName}";
    internal static byte[] SealBytes(byte[] plaintext, byte[]? key, string context) => key is not null && plaintext.Length > 0 ? Aead.Seal(key, context, plaintext) : plaintext;
    internal static byte[] OpenBytes(byte[] stored, byte[]? key, string context) => key is not null && Aead.IsVersioned(stored) ? Aead.Open(key, context, stored) : stored;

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
