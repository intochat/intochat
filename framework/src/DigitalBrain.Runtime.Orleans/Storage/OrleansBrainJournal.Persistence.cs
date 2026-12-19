using System.Text.Json;
using DigitalBrain.Cryptography;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Synapses;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed partial class OrleansBrainJournal
{
    public async Task<JournalRecord?> ReadRecord(NeuronId owner, string name, CancellationToken ct = default)
    {
        var record = await ReadRawRecordAsync(GrainOwnerKey(owner), name, ct).ConfigureAwait(false);
        return record is null ? null : new JournalRecord(record.Bytes, record.Version, record.StateType);
    }

    internal async Task<StoredNeuronRecord?> ReadRawRecordAsync(string ownerGrainId, string stateName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        var loaded = await _records.ReadAsync(ownerGrainId, stateName, ct).ConfigureAwait(false);
        if (loaded.Exists && stateName == DigitalBrain.Kernel.Subscriptions.RecordName)
        {
            FoldSubscriptionsAndTrackOwner(ownerGrainId, loaded.Bytes, StateChange.Write);
        }

        return loaded.ToStoredOrNull();
    }

    public async Task<CommitResult> Append(Commit commit, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if (commit.Publisher.Brain != Brain)
        {
            throw new UnauthorizedAccessException($"Neuron {commit.Publisher} may not write to brain {Brain}.");
        }

        if (commit.IsEmpty)
        {
            throw new ArgumentException("A commit needs a state change, signals or a cursor.", nameof(commit));
        }

        JournaledSignalPayload[] encoded = [.. commit.Signals.Select(signal =>
            _payloads.EncodeSignal(signal) with { TraceId = commit.Stamp.TraceId, CausationId = commit.Stamp.CausationId })];
        var outcome = await AppendRawAsync(GrainOwnerKey(commit.Publisher), commit.State?.ToRecord(), commit.Cursor?.ToRecord(), commit.Publisher.ToString(), encoded, ct).ConfigureAwait(false);
        return new CommitResult(outcome.Sequence, outcome.FirstSignal, new Position(outcome.FirstPosition), outcome.At);
    }

    internal async Task<AppendedSignalBatch> AppendSignalsOnlyAsync(NeuronId publisher, IReadOnlyList<Signal> signals, Stamp traceStamp, CancellationToken ct)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        JournaledSignalPayload[] encoded = [.. signals.Select(signal =>
            _payloads.EncodeSignal(signal) with { TraceId = traceStamp.TraceId, CausationId = traceStamp.CausationId })];
        var batch = await AppendEncodedSignalsToOutboxAsync(publisher.ToString(), encoded, ct).ConfigureAwait(false);
        var at = DateTimeOffset.FromUnixTimeMilliseconds(batch.AtUnixMs);
        IReadOnlyList<JournaledSignal> journaled = [.. signals.Select((sig, idx) =>
            new JournaledSignal(publisher, batch.FirstSignal + idx, sig, at, traceStamp.TraceId, traceStamp.CausationId))];
        return new AppendedSignalBatch(batch.BatchSequence, batch.FirstSignal, new Position(batch.FirstPosition), at, journaled);
    }

    internal async Task FlushOutboxMetadataIfDirtyAsync(CancellationToken ct)
    {
        if (!_outboxMetadataDirty) { return; }
        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_outboxMetadataDirty) { return; }
            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
            await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
            _outboxMetadataDirty = false;
        }
        finally { _outboxGate.Release(); }
    }

    internal async Task<(long Sequence, long FirstSignal, long FirstPosition, long LastSignal, long LastPosition, DateTimeOffset At)> AppendRawAsync(
        string ownerGrainId, RecordWrite? state, RecordWrite? side, string publisher, JournaledSignalPayload[] signals, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ValidateAppendInputs(state, side, publisher, signals);
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        var version = await WriteRecordsAsync(ownerGrainId, state, side, ct).ConfigureAwait(false);
        if (signals.Length == 0)
        {
            await FlushOutboxMetadataIfDirtyAsync(ct).ConfigureAwait(false);
            return EmptySignalOutcome(publisher, version);
        }

        var batch = await AppendEncodedSignalsToOutboxAsync(publisher, signals, ct).ConfigureAwait(false);
        return (version > 0 ? version : batch.BatchSequence, batch.FirstSignal, batch.FirstPosition, batch.FirstSignal + signals.Length - 1, batch.FirstPosition + signals.Length - 1, DateTimeOffset.FromUnixTimeMilliseconds(batch.AtUnixMs));
    }

    private static void ValidateAppendInputs(RecordWrite? state, RecordWrite? side, string publisher, JournaledSignalPayload[] signals)
    {
        if (state is not null && side is not null && side.Name == state.Name)
        {
            throw new ArgumentException("The cursor record must be another record of the owner.", nameof(side));
        }

        if (signals.Length > 0)
        {
            ArgumentException.ThrowIfNullOrEmpty(publisher);
        }
    }

    private async Task<long> WriteRecordsAsync(string ownerGrainId, RecordWrite? state, RecordWrite? side, CancellationToken ct)
    {
        if (state is not null && side is not null)
        {
            await _records.ValidateExpectedVersionAsync(ownerGrainId, state, ct).ConfigureAwait(false);
            await _records.ValidateExpectedVersionAsync(ownerGrainId, side, ct).ConfigureAwait(false);
        }

        long version = 0;
        if (state is not null) { version = (await _records.WriteExpectedVersionAsync(ownerGrainId, state, ct).ConfigureAwait(false)).Version; }
        if (side is not null)
        {
            var sideStamp = await _records.WriteExpectedVersionAsync(ownerGrainId, side, ct).ConfigureAwait(false);
            if (version == 0) { version = sideStamp.Version; }
        }
        return version;
    }

    private (long Sequence, long FirstSignal, long FirstPosition, long LastSignal, long LastPosition, DateTimeOffset At) EmptySignalOutcome(string publisher, long version)
    {
        long currentPos, currentPubLast;
        lock (_signalLock)
        {
            currentPos = _signals.Position;
            currentPubLast = string.IsNullOrEmpty(publisher) ? 0 : _signals.LastOf(publisher);
        }
        return (version, currentPubLast + 1, currentPos + 1, currentPubLast, currentPos, _time.GetUtcNow());
    }

    private async Task<SignalBatch<JournaledSignalPayload>> AppendEncodedSignalsToOutboxAsync(string publisher, JournaledSignalPayload[] signals, CancellationToken ct)
    {
        TaskCompletionSource wake;
        SignalBatch<JournaledSignalPayload> batch;
        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nowMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
            lock (_signalLock)
            {
                batch = _signals.Append(publisher, signals, nowMs);
                EnforceCapacityBoundLocked();
                RecalculateSignalBytesLocked();
                wake = _appended;
                _appended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
            await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
            _outboxMetadataDirty = false;
        }
        finally { _outboxGate.Release(); }

        _ = wake.TrySetResult();
        return batch;
    }

    public async Task CheckpointAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            KeyValuePair<string, PublisherRange>[] publishers;
            lock (_signalLock) { publishers = [.. _signals.SnapshotMarks()]; }
            var changed = await TrimPublishersAsync(publishers, ct).ConfigureAwait(false);
            if (changed || _outboxMetadataDirty)
            {
                lock (_signalLock) { RecalculateSignalBytesLocked(); }
                var store = _coordinator.ResolveBackingStore(Brain.Value);
                var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
                await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
                _outboxMetadataDirty = false;
            }
        }
        finally { _outboxGate.Release(); }
    }

    private async Task<bool> TrimPublishersAsync(KeyValuePair<string, PublisherRange>[] publishers, CancellationToken ct)
    {
        var changed = false;
        foreach (var (pub, range) in publishers)
        {
            if (range.Last <= 0 || !NeuronId.TryParse(pub, out var publisherId)) { continue; }
            var floorSeq = await _retention.FloorFor(Brain.Value, publisherId, range.Last, window => CountSignalsNewerThan(pub, _time.GetUtcNow() - window), ct).ConfigureAwait(false);
            if (floorSeq <= range.Floor) { continue; }
            lock (_signalLock)
            {
                var floorPos = _signals.PositionAt(pub, floorSeq);
                if (floorPos <= 0) { floorPos = Math.Max(_signals.FloorOf(pub), floorSeq >= range.Last ? range.LastPosition : 0); }
                _signals.Trim(pub, floorSeq, floorPos);
                changed = true;
            }
        }
        return changed;
    }

    internal async Task PromoteToDurableAsync(EphemeralGrainStorage ephemeral, IGrainStorage durable, byte[]? encryptionKey, CancellationToken ct)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ephemeral.CopyAllToAsync(durable, (rawGrain, stateName, stored) => SealPromotedRecord(Brain.Value, rawGrain, stateName, stored, encryptionKey), ct).ConfigureAwait(false);
            _records.ResetCachedStamps();
            _outboxETag = null;
            _outboxExists = false;
            var probe = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
            await durable.ReadStateAsync(OutboxStateName, OutboxGrainId(), probe).ConfigureAwait(false);
            if (probe.RecordExists) { _outboxExists = true; _outboxETag = probe.ETag; }
            await PersistOutboxLockedAsync(durable, encryptionKey).ConfigureAwait(false);
            _outboxMetadataDirty = false;
        }
        finally { _outboxGate.Release(); }
    }

    internal static StoredNeuronRecord SealPromotedRecord(string brainId, string rawGrain, string stateName, StoredNeuronRecord stored, byte[]? encryptionKey)
    {
        if (encryptionKey is null || stored.Bytes.Length == 0 || Aead.IsVersioned(stored.Bytes)) { return stored; }
        var context = string.Equals(stateName, OutboxStateName, StringComparison.Ordinal)
            ? OutboxAeadContext(brainId)
            : SealingBrainRecordStore.RecordAeadContext(brainId, rawGrain, stateName.StartsWith("db.", StringComparison.Ordinal) ? stateName[3..] : stateName);
        return new StoredNeuronRecord { Bytes = Aead.Seal(encryptionKey, context, stored.Bytes), Version = stored.Version, StateType = stored.StateType };
    }
}
