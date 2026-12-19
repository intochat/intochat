using System.Text.Json;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Synapses;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed partial class OrleansBrainJournal
{
    internal async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_loaded) { return; }
        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) { return; }
            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
            var persisted = await ReadPersistedOutboxAsync(store, key).ConfigureAwait(false);
            var migratedLegacyRecords = persisted is not null && await HydrateSubscriptionsAsync(persisted, store, key, ct).ConfigureAwait(false);
            RestoreSignals(persisted);
            if (migratedLegacyRecords)
            {
                await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
            }
        }
        finally { _outboxGate.Release(); }
    }

    private async Task<PersistedBrainOutbox?> ReadPersistedOutboxAsync(IGrainStorage store, byte[]? key)
    {
        var outboxState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
        await store.ReadStateAsync(OutboxStateName, OutboxGrainId(), outboxState).ConfigureAwait(false);
        if (!outboxState.RecordExists || outboxState.State is not { Bytes.Length: > 0 })
        {
            return null;
        }

        _outboxExists = true;
        _outboxETag = outboxState.ETag;
        var rawOutbox = SealingBrainRecordStore.OpenBytes(outboxState.State.Bytes, key, OutboxAeadContext(Brain.Value));
        return JsonSerializer.Deserialize(rawOutbox, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
    }

    private async Task<bool> HydrateSubscriptionsAsync(PersistedBrainOutbox persisted, IGrainStorage store, byte[]? key, CancellationToken ct)
    {
        var migrated = await MigrateLegacyRecordsAsync(persisted.Records, store, key).ConfigureAwait(false);
        var hydratedOwners = new HashSet<string>(StringComparer.Ordinal);
        lock (_signalLock)
        {
            foreach (var o in _subscriptionOwners) { _ = hydratedOwners.Add(o); }
        }

        foreach (var owner in persisted.SubscriptionOwners ?? [])
        {
            if (string.IsNullOrWhiteSpace(owner) || !hydratedOwners.Add(owner)) { continue; }
            var subRecord = await _records.ReadAsync(owner, DigitalBrain.Kernel.Subscriptions.RecordName, ct).ConfigureAwait(false);
            if (subRecord.Exists)
            {
                FoldSubscriptionsAndTrackOwner(owner, subRecord.Bytes, StateChange.Write);
            }
        }

        return migrated;
    }

    private async Task<bool> MigrateLegacyRecordsAsync(PersistedOwnerRecords[]? embeddedRecords, IGrainStorage store, byte[]? key)
    {
        if (embeddedRecords is not { Length: > 0 }) { return false; }
        var migrated = false;
        foreach (var ownerGroup in embeddedRecords)
        {
            if (string.IsNullOrWhiteSpace(ownerGroup.Owner) || ownerGroup.Records is not { Length: > 0 }) { continue; }
            foreach (var rec in ownerGroup.Records)
            {
                var effective = await _records.MigrateEmbeddedRecordAsync(store, key, ownerGroup.Owner, rec).ConfigureAwait(false);
                migrated = true;
                if (rec.Name == DigitalBrain.Kernel.Subscriptions.RecordName && effective.Exists)
                {
                    FoldSubscriptionsAndTrackOwner(ownerGroup.Owner, effective.Bytes, StateChange.Write);
                }
            }
        }

        return migrated;
    }

    private void RestoreSignals(PersistedBrainOutbox? persisted)
    {
        lock (_signalLock)
        {
            if (persisted is not null)
            {
                var marks = new Dictionary<string, PublisherRange>(StringComparer.Ordinal);
                var floors = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var m in persisted.Marks ?? [])
                {
                    marks[m.Publisher] = new PublisherRange(m.Floor, m.Last, m.LastPosition);
                    if (m.FloorPosition > 0) { floors[m.Publisher] = m.FloorPosition; }
                }

                var held = (persisted.Held ?? []).Select(static b => new SignalBatch<JournaledSignalPayload>(b.Sequence, b.Publisher, b.Signals, b.FirstSignal, b.FirstPosition, b.AtUnixMs));
                var trimmed = (persisted.Trimmed ?? []).Select(static t => new TrimmedRange(t.Publisher, t.FirstPosition, t.LastPosition, t.FirstSignal, t.LastSignal));
                _signals.Restore(persisted.Sequence, persisted.Position, marks, held, trimmed, floors);
                RecalculateSignalBytesLocked();
            }

            _loaded = true;
        }
    }

    private void OnRecordCommitted(string ownerGrainId, RecordWrite write)
    {
        if (write.Name != DigitalBrain.Kernel.Subscriptions.RecordName) { return; }
        if (write.Change == StateChange.Clear)
        {
            lock (_signalLock)
            {
                if (_subscriptionOwners.Remove(ownerGrainId)) { _outboxMetadataDirty = true; }
            }
            TryFoldSubscriptions(ownerGrainId, ReadOnlyMemory<byte>.Empty, StateChange.Clear);
            return;
        }

        FoldSubscriptionsAndTrackOwner(ownerGrainId, write.Bytes, StateChange.Write);
    }

    private void FoldSubscriptionsAndTrackOwner(string ownerGrainId, ReadOnlyMemory<byte> bytes, StateChange change)
    {
        lock (_signalLock)
        {
            if (_subscriptionOwners.Add(ownerGrainId)) { _outboxMetadataDirty = true; }
        }
        TryFoldSubscriptions(ownerGrainId, bytes, change);
    }

    private async Task PersistOutboxLockedAsync(IGrainStorage store, byte[]? key)
    {
        var snapshot = BuildOutboxSnapshot();
        var json = JsonSerializer.SerializeToUtf8Bytes(snapshot, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        var sealedBytes = SealingBrainRecordStore.SealBytes(json, key, OutboxAeadContext(Brain.Value));
        var envelope = new StoredNeuronRecord { Bytes = sealedBytes, Version = snapshot.Sequence, StateType = "brain.outbox" };
        var state = new GrainState<StoredNeuronRecord>(envelope) { ETag = _outboxETag, RecordExists = _outboxExists };
        try
        {
            await store.WriteStateAsync(OutboxStateName, OutboxGrainId(), state).ConfigureAwait(false);
        }
        catch (InconsistentStateException)
        {
            var latest = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
            await store.ReadStateAsync(OutboxStateName, OutboxGrainId(), latest).ConfigureAwait(false);
            state.ETag = latest.ETag;
            state.RecordExists = latest.RecordExists;
            await store.WriteStateAsync(OutboxStateName, OutboxGrainId(), state).ConfigureAwait(false);
        }

        _outboxETag = state.ETag;
        _outboxExists = true;
    }

    private PersistedBrainOutbox BuildOutboxSnapshot()
    {
        lock (_signalLock)
        {
            var floors = _signals.SnapshotFloors();
            var marks = _signals.SnapshotMarks()
                .Select(kv => new PersistedPublisherMark(kv.Key, kv.Value.Floor, floors.GetValueOrDefault(kv.Key, 0), kv.Value.Last, kv.Value.LastPosition))
                .ToArray();
            var trimmed = _signals.TrimmedRanges
                .TakeLast(MaxHeldEntries)
                .Select(static t => new PersistedTrimmedRange(t.Publisher, t.FirstPosition, t.LastPosition, t.FirstSignal, t.LastSignal))
                .ToArray();
            var held = _signals.HeldEntries
                .Select(static e => new PersistedHeldBatch(e.BatchSequence, e.Publisher, e.Signals as JournaledSignalPayload[] ?? [.. e.Signals], e.FirstSignal, e.FirstPosition, e.AtUnixMs))
                .ToArray();
            return new PersistedBrainOutbox(_signals.BatchSequence, _signals.Position, marks, trimmed, held, [.. _subscriptionOwners], Records: null);
        }
    }

    private void EnforceCapacityBoundLocked()
    {
        while (_signals.HeldEntries.Count > MaxHeldEntries)
        {
            var oldest = _signals.HeldEntries[0];
            _signals.Trim(oldest.Publisher, oldest.FirstSignal + oldest.Signals.Count - 1, oldest.FirstPosition + oldest.Signals.Count - 1);
        }
    }

    private void RecalculateSignalBytesLocked()
    {
        long total = 0;
        foreach (var entry in _signals.HeldEntries)
        {
            for (var i = 0; i < entry.Signals.Count; i++)
            {
                total += entry.Signals[i].Json.Length + entry.Signals[i].Type.Length;
            }
        }
        _ = Interlocked.Exchange(ref _signalBytes, total);
    }

    private long BrainWideFloorLocked()
        => _signals.HeldEntries.Count == 0 ? _signals.Position : Math.Max(0, _signals.HeldEntries[0].FirstPosition - 1);

    private long CountSignalsNewerThan(string publisher, DateTimeOffset cutoff)
    {
        var cutoffMs = cutoff.ToUnixTimeMilliseconds();
        lock (_signalLock)
        {
            long count = 0;
            foreach (var entry in _signals.HeldEntries)
            {
                if (string.Equals(entry.Publisher, publisher, StringComparison.Ordinal) && entry.AtUnixMs > cutoffMs) { count += entry.Signals.Count; }
            }
            return count;
        }
    }

    private void TryFoldSubscriptions(string ownerGrainId, ReadOnlyMemory<byte> bytes, StateChange change)
    {
        var candidate = SynapseObservation.SubscriberOf(ownerGrainId)
            ?? (ownerGrainId.StartsWith(HeldSynapses.OwnerPrefix, StringComparison.Ordinal) ? ownerGrainId[HeldSynapses.OwnerPrefix.Length..] : ownerGrainId);
        if (NeuronId.TryParse(candidate, out var subscriberId))
        {
            _subscriptions.Fold(subscriberId, bytes, change, owner: ownerGrainId);
        }
    }

    internal static string GrainOwnerKey(NeuronId id) => SealingBrainRecordStore.GrainOwnerKey(id);
    private GrainId OutboxGrainId() => GrainId.Create("brain.journal", Brain.Value);
    private static string OutboxAeadContext(string brainId) => $"brain-outbox|{brainId}";

    private Signal DecodeOrUnknown(JournaledSignalPayload payload)
        => _payloads.Types.TryResolve(payload.Type, out _) ? _payloads.DecodeSignal(payload) : new UnknownSignal(payload.Type) { Json = payload.Json };
}
