using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Brains;
using DigitalBrain.Cryptography;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

/// <summary>
/// Per-brain runtime coordinator backed by official Orleans <see cref="IGrainStorage"/> for AEAD-sealed durable state,
/// cursors, and signal outbox persistence, paired with <see cref="Orleans.BroadcastChannel"/> for live SSE UI frames.
/// </summary>
internal sealed class OrleansBrainCoordinator : IBrainResidencyStorage, IDisposable
{
    internal const string BroadcastProviderName = "BrainUi";

    private readonly IServiceProvider _services;
    private readonly RuntimeOptions _runtime;
    private readonly JournalPayloads _payloads;
    private readonly TimeProvider _time;
    private readonly IRetentionPolicy _retention;
    private readonly IBrainResidencyRegistry? _residency;
    private readonly BrainStorageKeys? _keys;
    private readonly ConcurrentDictionary<string, OrleansBrainJournal> _journals = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LocalMemoryGrainStorage> _ephemeralStores = new(StringComparer.Ordinal);

    internal Action<OrleansBrainJournal>? OnJournalCreated { get; set; }

    public OrleansBrainCoordinator(
        IServiceProvider services,
        RuntimeOptions runtime,
        JournalPayloads payloads,
        TimeProvider time,
        IRetentionPolicy retention,
        IBrainResidencyRegistry? residency = null,
        BrainStorageKeys? keys = null)
    {
        _services = services;
        _runtime = runtime;
        _payloads = payloads;
        _time = time;
        _retention = retention;
        _residency = residency;
        _keys = keys;
    }

    public JournalPayloads Payloads => _payloads;

    public IReadOnlyCollection<OrleansBrainJournal> Opened => [.. _journals.Values];

    public OrleansBrainJournal For(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        return _journals.GetOrAdd(brainId, CreateJournal);
    }

    public OrleansBrainJournal? TryOpen(string brainId)
        => !string.IsNullOrWhiteSpace(brainId) && _journals.TryGetValue(brainId, out var journal) ? journal : null;

    internal IGrainStorage ResolveBackingStore(string brainId)
    {
        if (_residency is not null && _residency.TryGetEphemeral(brainId, out _))
        {
            return _ephemeralStores.GetOrAdd(brainId, id => new LocalMemoryGrainStorage("ephemeral", id));
        }

        return ResolveDurableStore();
    }

    internal IGrainStorage ResolveDurableStore()
        => _services.GetKeyedService<IGrainStorage>(_runtime.PlatformGrainStorage)
            ?? throw new InvalidOperationException($"Grain store '{_runtime.PlatformGrainStorage}' is not registered.");

    internal async Task<byte[]?> TryGetEncryptionKeyAsync(string brainId, IGrainStorage store, CancellationToken ct)
    {
        if (store is LocalMemoryGrainStorage || _keys is null || string.IsNullOrEmpty(brainId) || brainId.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return await _keys.GetOrCreate(brainId, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Minimal unit-test silos without a configured master key keep unsealed records.
            return null;
        }
    }

    public async Task PromoteAsync(string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (!_ephemeralStores.TryRemove(brainId, out var ephemeral))
        {
            return;
        }

        var durable = ResolveDurableStore();
        var key = await TryGetEncryptionKeyAsync(brainId, durable, ct).ConfigureAwait(false);

        if (_journals.TryGetValue(brainId, out var journal))
        {
            await journal.PromoteToDurableAsync(ephemeral, durable, key, ct).ConfigureAwait(false);
        }
        else
        {
            await ephemeral.CopyAllToAsync(
                durable,
                (rawGrain, stateName, stored) => OrleansBrainJournal.SealPromotedRecord(brainId, rawGrain, stateName, stored, key),
                ct).ConfigureAwait(false);
        }
    }

    public Task EvictAsync(string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (_residency is not null && !_residency.TryGetEphemeral(brainId, out _))
        {
            return Task.CompletedTask;
        }

        _ephemeralStores.TryRemove(brainId, out _);
        if (_journals.TryRemove(brainId, out var removed))
        {
            removed.Dispose();
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var (_, journal) in _journals)
        {
            journal.Dispose();
        }
        _journals.Clear();
    }

    public long GetMemoryUsedBytes(string brainId)
        => TryOpen(brainId)?.EstimatedSignalBytes ?? 0;

    private OrleansBrainJournal CreateJournal(string brainId)
    {
        var journal = new OrleansBrainJournal(this, new BrainId(brainId), _payloads, _time, _retention);
        OnJournalCreated?.Invoke(journal);
        return journal;
    }
}

/// <summary>
/// Envelope stored in official Orleans <see cref="IGrainStorage"/> for each neuron state, cursor, or brain outbox record.
/// </summary>
[global::Orleans.GenerateSerializer, global::Orleans.Alias("storage.orleans-neuron-record")]
public sealed class StoredNeuronRecord
{
    [global::Orleans.Id(0)]
    public byte[] Bytes { get; set; } = [];

    [global::Orleans.Id(1)]
    public long Version { get; set; }

    [global::Orleans.Id(2)]
    public string? StateType { get; set; }
}

/// <summary>
/// Broadcast frame pushed over <see cref="global::Orleans.BroadcastChannel"/> whenever signals are published in a brain.
/// </summary>
[global::Orleans.GenerateSerializer, global::Orleans.Alias("storage.brain-signal-frame")]
public sealed record BrainSignalBroadcastFrame(
    [property: global::Orleans.Id(0)] string BrainId,
    [property: global::Orleans.Id(1)] long Sequence,
    [property: global::Orleans.Id(2)] long Position,
    [property: global::Orleans.Id(3)] string Publisher,
    [property: global::Orleans.Id(4)] string Alias,
    [property: global::Orleans.Id(5)] byte[] Json,
    [property: global::Orleans.Id(6)] string? TraceId,
    [property: global::Orleans.Id(7)] string? CausationId,
    [property: global::Orleans.Id(8)] long AtUnixMs);

internal sealed record PersistedPublisherMark(
    string Publisher,
    long Floor,
    long FloorPosition,
    long Last,
    long LastPosition);

internal sealed record PersistedTrimmedRange(
    string Publisher,
    long FirstPosition,
    long LastPosition,
    long FirstSignal,
    long LastSignal);

internal sealed record PersistedHeldBatch(
    long Sequence,
    string Publisher,
    JournaledSignalPayload[] Signals,
    long FirstSignal,
    long FirstPosition,
    long AtUnixMs);

internal sealed record PersistedNeuronRecord(
    string Name,
    byte[] Bytes,
    long Version,
    string? StateType);

internal sealed record PersistedOwnerRecords(
    string Owner,
    PersistedNeuronRecord[] Records);

internal sealed record PersistedBrainOutbox(
    long Sequence,
    long Position,
    PersistedPublisherMark[] Marks,
    PersistedTrimmedRange[] Trimmed,
    PersistedHeldBatch[] Held,
    string[] SubscriptionOwners,
    PersistedOwnerRecords[]? Records = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(StoredNeuronRecord))]
[JsonSerializable(typeof(PersistedBrainOutbox))]
internal partial class BrainOutboxJsonContext : JsonSerializerContext;

internal readonly record struct AppendedSignalBatch(
    long BatchSequence,
    long FirstSequence,
    Position FirstPosition,
    DateTimeOffset At,
    IReadOnlyList<JournaledSignal> Journaled);

/// <summary>
/// Implements <see cref="IBrainJournal"/> and <see cref="IJournalView"/> by composing two decoupled DDD responsibilities:
/// <list type="number">
/// <item><description><see cref="SealingBrainRecordStore"/>: independent per-neuron state and cursor storage with true backing ETags and zero in-memory payload caching.</description></item>
/// <item><description><see cref="SignalJournal{TSignal}"/>: ordered per-brain signal ring buffer, retention trimming, and <see cref="SubscriptionIndex"/>.</description></item>
/// </list>
/// </summary>
internal sealed class OrleansBrainJournal : IBrainJournal, IJournalView, IDisposable
{
    private const int MaxHeldEntries = 4_096;
    private const string OutboxStateName = "db._outbox";

    private readonly OrleansBrainCoordinator _coordinator;
    private readonly JournalPayloads _payloads;
    private readonly TimeProvider _time;
    private readonly IRetentionPolicy _retention;
    private readonly SemaphoreSlim _outboxGate = new(1, 1);
    private readonly Lock _signalLock = new();
    private readonly SignalJournal<JournaledSignalPayload> _signals = new();
    private readonly SubscriptionIndex _subscriptions = new();
    private readonly HashSet<string> _subscriptionOwners = new(StringComparer.Ordinal);
    private readonly SealingBrainRecordStore _records;

    private volatile bool _loaded;
    private volatile bool _outboxMetadataDirty;
    private string? _outboxETag;
    private bool _outboxExists;
    private long _signalBytes;
    private TaskCompletionSource _appended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public OrleansBrainJournal(
        OrleansBrainCoordinator coordinator,
        BrainId brain,
        JournalPayloads payloads,
        TimeProvider time,
        IRetentionPolicy retention)
    {
        _coordinator = coordinator;
        Brain = brain;
        _payloads = payloads;
        _time = time;
        _retention = retention;
        _records = new SealingBrainRecordStore(coordinator, brain, OnRecordCommitted);
    }

    public BrainId Brain { get; }

    public JournalPayloads Payloads => _payloads;

    public SealingBrainRecordStore Records => _records;

    public Fanout? Fanout { get; set; }

    public SubscriptionIndex Subscriptions
    {
        get
        {
            EnsureLoadedSync();
            return _subscriptions;
        }
    }

    public long EstimatedSignalBytes => Interlocked.Read(ref _signalBytes);

    public Position Last
    {
        get
        {
            EnsureLoadedSync();
            lock (_signalLock) { return new Position(_signals.Position); }
        }
    }

    public Position FloorOf(NeuronId? publisher)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            return publisher is { } p
                ? new Position(_signals.FloorOf(p.ToString()))
                : new Position(BrainWideFloorLocked());
        }
    }

    public Position LastOf(NeuronId publisher)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            return new Position(_signals.LastPositionOf(publisher.ToString()));
        }
    }

    public IEnumerable<AliasMark> Marks(NeuronId? publisher)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            var pubFilter = publisher?.ToString();
            var map = new Dictionary<(string Publisher, string Alias), Position>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (pubFilter is not null && !string.Equals(entry.Publisher, pubFilter, StringComparison.Ordinal))
                {
                    continue;
                }
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    map[(entry.Publisher, entry.Signals[i].Type)] = new Position(entry.FirstPosition + i);
                }
            }
            return [.. map.Where(static kv => NeuronId.TryParse(kv.Key.Publisher, out _))
                .Select(static kv => new AliasMark(NeuronId.Parse(kv.Key.Publisher), kv.Key.Alias, kv.Value))];
        }
    }

    public long SequenceAt(NeuronId publisher, Position position)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            return _signals.SequenceAt(publisher.ToString(), position.Value);
        }
    }

    internal Position PositionAt(NeuronId publisher, long sequence)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            var pos = _signals.PositionAt(publisher.ToString(), sequence);
            return pos > 0 ? new Position(pos) : new Position(_signals.Position);
        }
    }

    public async Task<JournalPage> ReadAfter(Position after, NeuronId? publisher, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        lock (_signalLock)
        {
            var pubFilter = publisher?.ToString();
            var floor = publisher is { } p
                ? new Position(_signals.FloorOf(p.ToString()))
                : new Position(BrainWideFloorLocked());
            var last = publisher is { } p2
                ? new Position(_signals.LastPositionOf(p2.ToString()))
                : new Position(_signals.Position);

            var list = new List<PositionedSignal>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (pubFilter is not null && !string.Equals(entry.Publisher, pubFilter, StringComparison.Ordinal))
                {
                    continue;
                }
                if (entry.FirstPosition + entry.Signals.Count - 1 <= after.Value)
                {
                    continue;
                }
                if (!NeuronId.TryParse(entry.Publisher, out var pubId))
                {
                    continue;
                }
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    var pos = entry.FirstPosition + i;
                    if (pos <= after.Value) { continue; }
                    var payload = entry.Signals[i];
                    var seq = publisher is null ? pos : entry.FirstSignal + i;
                    var decoded = DecodeOrUnknown(payload);
                    var journaled = new JournaledSignal(
                        pubId,
                        seq,
                        decoded,
                        DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs),
                        payload.TraceId,
                        payload.CausationId);
                    list.Add(new PositionedSignal(new Position(pos), payload.Type, journaled));
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }

            return new JournalPage(floor, last, list);
        }
    }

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

        var ownerKey = GrainOwnerKey(commit.Publisher);
        var outcome = await AppendRawAsync(
            ownerKey,
            commit.State?.ToRecord(),
            commit.Cursor?.ToRecord(),
            commit.Publisher.ToString(),
            encoded,
            ct).ConfigureAwait(false);

        return new CommitResult(outcome.Sequence, outcome.FirstSignal, new Position(outcome.FirstPosition), outcome.At);
    }

    internal async Task<AppendedSignalBatch> AppendSignalsOnlyAsync(
        NeuronId publisher,
        IReadOnlyList<Signal> signals,
        Stamp traceStamp,
        CancellationToken ct)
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
        if (!_outboxMetadataDirty)
        {
            return;
        }

        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_outboxMetadataDirty)
            {
                return;
            }
            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
            await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
            _outboxMetadataDirty = false;
        }
        finally
        {
            _outboxGate.Release();
        }
    }

    internal async Task<(long Sequence, long FirstSignal, long FirstPosition, long LastSignal, long LastPosition, DateTimeOffset At)> AppendRawAsync(
        string ownerGrainId,
        RecordWrite? state,
        RecordWrite? side,
        string publisher,
        JournaledSignalPayload[] signals,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (state is not null && side is not null && side.Name == state.Name)
        {
            throw new ArgumentException("The cursor record must be another record of the owner.", nameof(side));
        }
        if (signals.Length > 0)
        {
            ArgumentException.ThrowIfNullOrEmpty(publisher);
        }

        await EnsureLoadedAsync(ct).ConfigureAwait(false);

        // Pre-validate both expected versions when writing two records together so a stale side cursor refuses the whole commit
        // before mutating the primary state record.
        if (state is not null && side is not null)
        {
            await _records.ValidateExpectedVersionAsync(ownerGrainId, state, ct).ConfigureAwait(false);
            await _records.ValidateExpectedVersionAsync(ownerGrainId, side, ct).ConfigureAwait(false);
        }

        long version = 0;
        if (state is not null)
        {
            var stateStamp = await _records.WriteExpectedVersionAsync(ownerGrainId, state, ct).ConfigureAwait(false);
            version = stateStamp.Version;
        }
        if (side is not null)
        {
            var sideStamp = await _records.WriteExpectedVersionAsync(ownerGrainId, side, ct).ConfigureAwait(false);
            if (version == 0)
            {
                version = sideStamp.Version;
            }
        }

        if (signals.Length == 0)
        {
            await FlushOutboxMetadataIfDirtyAsync(ct).ConfigureAwait(false);
            long currentPos;
            long currentPubLast;
            lock (_signalLock)
            {
                currentPos = _signals.Position;
                currentPubLast = string.IsNullOrEmpty(publisher) ? 0 : _signals.LastOf(publisher);
            }
            return (version, currentPubLast + 1, currentPos + 1, currentPubLast, currentPos, _time.GetUtcNow());
        }

        var batch = await AppendEncodedSignalsToOutboxAsync(publisher, signals, ct).ConfigureAwait(false);
        var effectiveVersion = version > 0 ? version : batch.BatchSequence;
        var lastSignal = batch.FirstSignal + signals.Length - 1;
        var lastPosition = batch.FirstPosition + signals.Length - 1;
        return (effectiveVersion, batch.FirstSignal, batch.FirstPosition, lastSignal, lastPosition, DateTimeOffset.FromUnixTimeMilliseconds(batch.AtUnixMs));
    }

    private async Task<SignalBatch<JournaledSignalPayload>> AppendEncodedSignalsToOutboxAsync(
        string publisher,
        JournaledSignalPayload[] signals,
        CancellationToken ct)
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
        finally
        {
            _outboxGate.Release();
        }

        wake.TrySetResult();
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
            lock (_signalLock)
            {
                publishers = [.. _signals.SnapshotMarks()];
            }

            var changed = false;
            foreach (var (pub, range) in publishers)
            {
                if (range.Last <= 0 || !NeuronId.TryParse(pub, out var publisherId))
                {
                    continue;
                }

                var floorSeq = await _retention.FloorFor(
                    Brain.Value,
                    publisherId,
                    range.Last,
                    window => CountSignalsNewerThan(pub, _time.GetUtcNow() - window),
                    ct).ConfigureAwait(false);

                if (floorSeq <= range.Floor)
                {
                    continue;
                }

                lock (_signalLock)
                {
                    var floorPos = _signals.PositionAt(pub, floorSeq);
                    if (floorPos <= 0)
                    {
                        floorPos = Math.Max(_signals.FloorOf(pub), floorSeq >= range.Last ? range.LastPosition : 0);
                    }
                    _signals.Trim(pub, floorSeq, floorPos);
                    changed = true;
                }
            }

            if (changed || _outboxMetadataDirty)
            {
                lock (_signalLock)
                {
                    RecalculateSignalBytesLocked();
                }
                var store = _coordinator.ResolveBackingStore(Brain.Value);
                var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
                await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
                _outboxMetadataDirty = false;
            }
        }
        finally
        {
            _outboxGate.Release();
        }
    }

    internal async Task PromoteToDurableAsync(
        LocalMemoryGrainStorage ephemeral,
        IGrainStorage durable,
        byte[]? encryptionKey,
        CancellationToken ct)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ephemeral.CopyAllToAsync(
                durable,
                (rawGrain, stateName, stored) => SealPromotedRecord(Brain.Value, rawGrain, stateName, stored, encryptionKey),
                ct).ConfigureAwait(false);

            // Reset cached stamps so subsequent durable writes fetch real durable ETags (for example Azure Blob HTTP ETags).
            _records.ResetCachedStamps();

            _outboxETag = null;
            _outboxExists = false;
            var probe = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
            await durable.ReadStateAsync(OutboxStateName, OutboxGrainId(), probe).ConfigureAwait(false);
            if (probe.RecordExists)
            {
                _outboxExists = true;
                _outboxETag = probe.ETag;
            }
            await PersistOutboxLockedAsync(durable, encryptionKey).ConfigureAwait(false);
            _outboxMetadataDirty = false;
        }
        finally
        {
            _outboxGate.Release();
        }
    }

    internal static StoredNeuronRecord SealPromotedRecord(
        string brainId,
        string rawGrain,
        string stateName,
        StoredNeuronRecord stored,
        byte[]? encryptionKey)
    {
        if (encryptionKey is null || stored.Bytes.Length == 0 || Aead.IsVersioned(stored.Bytes))
        {
            return stored;
        }

        var context = string.Equals(stateName, OutboxStateName, StringComparison.Ordinal)
            ? OutboxAeadContext(brainId)
            : SealingBrainRecordStore.RecordAeadContext(
                brainId,
                rawGrain,
                stateName.StartsWith("db.", StringComparison.Ordinal) ? stateName[3..] : stateName);

        return new StoredNeuronRecord
        {
            Bytes = Aead.Seal(encryptionKey, context, stored.Bytes),
            Version = stored.Version,
            StateType = stored.StateType,
        };
    }

    internal async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_loaded) { return; }

        await _outboxGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) { return; }

            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);

            var outboxState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
            await store.ReadStateAsync(OutboxStateName, OutboxGrainId(), outboxState).ConfigureAwait(false);

            PersistedBrainOutbox? persisted = null;
            if (outboxState.RecordExists && outboxState.State is { Bytes.Length: > 0 })
            {
                _outboxExists = true;
                _outboxETag = outboxState.ETag;
                var rawOutbox = SealingBrainRecordStore.OpenBytes(outboxState.State.Bytes, key, OutboxAeadContext(Brain.Value));
                persisted = JsonSerializer.Deserialize(rawOutbox, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
            }

            var migratedLegacyRecords = false;
            if (persisted is not null)
            {
                if (persisted.Records is { Length: > 0 } embeddedRecords)
                {
                    foreach (var ownerGroup in embeddedRecords)
                    {
                        if (string.IsNullOrWhiteSpace(ownerGroup.Owner) || ownerGroup.Records is not { Length: > 0 })
                        {
                            continue;
                        }
                        foreach (var rec in ownerGroup.Records)
                        {
                            var effective = await _records.MigrateEmbeddedRecordAsync(store, key, ownerGroup.Owner, rec).ConfigureAwait(false);
                            migratedLegacyRecords = true;
                            if (rec.Name == DigitalBrain.Kernel.Subscriptions.RecordName && effective.Exists)
                            {
                                lock (_signalLock) { _subscriptionOwners.Add(ownerGroup.Owner); }
                                TryFoldSubscriptions(ownerGroup.Owner, effective.Bytes, StateChange.Write);
                            }
                        }
                    }
                }

                var hydratedOwners = new HashSet<string>(StringComparer.Ordinal);
                lock (_signalLock)
                {
                    foreach (var o in _subscriptionOwners) { hydratedOwners.Add(o); }
                }

                foreach (var owner in persisted.SubscriptionOwners ?? [])
                {
                    if (string.IsNullOrWhiteSpace(owner) || !hydratedOwners.Add(owner))
                    {
                        continue;
                    }
                    var subRecord = await _records.ReadAsync(owner, DigitalBrain.Kernel.Subscriptions.RecordName, ct).ConfigureAwait(false);
                    if (subRecord.Exists)
                    {
                        lock (_signalLock) { _subscriptionOwners.Add(owner); }
                        TryFoldSubscriptions(owner, subRecord.Bytes, StateChange.Write);
                    }
                }
            }

            lock (_signalLock)
            {
                if (persisted is not null)
                {
                    var marks = new Dictionary<string, PublisherRange>(StringComparer.Ordinal);
                    var floors = new Dictionary<string, long>(StringComparer.Ordinal);
                    foreach (var m in persisted.Marks ?? [])
                    {
                        marks[m.Publisher] = new PublisherRange(m.Floor, m.Last, m.LastPosition);
                        if (m.FloorPosition > 0)
                        {
                            floors[m.Publisher] = m.FloorPosition;
                        }
                    }

                    var held = (persisted.Held ?? []).Select(static b => new SignalBatch<JournaledSignalPayload>(
                        b.Sequence,
                        b.Publisher,
                        b.Signals,
                        b.FirstSignal,
                        b.FirstPosition,
                        b.AtUnixMs));

                    var trimmed = (persisted.Trimmed ?? []).Select(static t =>
                        new TrimmedRange(t.Publisher, t.FirstPosition, t.LastPosition, t.FirstSignal, t.LastSignal));

                    _signals.Restore(persisted.Sequence, persisted.Position, marks, held, trimmed, floors);
                    RecalculateSignalBytesLocked();
                }

                _loaded = true;
            }

            if (migratedLegacyRecords)
            {
                await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
            }
        }
        finally
        {
            _outboxGate.Release();
        }
    }

    private void EnsureLoadedSync()
    {
        if (!_loaded)
        {
            EnsureLoadedAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    private void OnRecordCommitted(string ownerGrainId, RecordWrite write)
    {
        if (write.Name != DigitalBrain.Kernel.Subscriptions.RecordName)
        {
            return;
        }

        if (write.Change == StateChange.Clear)
        {
            lock (_signalLock)
            {
                if (_subscriptionOwners.Remove(ownerGrainId))
                {
                    _outboxMetadataDirty = true;
                }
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
            if (_subscriptionOwners.Add(ownerGrainId))
            {
                _outboxMetadataDirty = true;
            }
        }
        TryFoldSubscriptions(ownerGrainId, bytes, change);
    }

    private async Task PersistOutboxLockedAsync(IGrainStorage store, byte[]? key)
    {
        PersistedBrainOutbox snapshot;
        lock (_signalLock)
        {
            var floors = _signals.SnapshotFloors();
            var marks = _signals.SnapshotMarks()
                .Select(kv => new PersistedPublisherMark(
                    kv.Key,
                    kv.Value.Floor,
                    floors.GetValueOrDefault(kv.Key, 0),
                    kv.Value.Last,
                    kv.Value.LastPosition))
                .ToArray();

            var trimmed = _signals.TrimmedRanges
                .TakeLast(MaxHeldEntries)
                .Select(static t => new PersistedTrimmedRange(t.Publisher, t.FirstPosition, t.LastPosition, t.FirstSignal, t.LastSignal))
                .ToArray();

            var held = _signals.HeldEntries
                .Select(static e => new PersistedHeldBatch(
                    e.BatchSequence,
                    e.Publisher,
                    e.Signals as JournaledSignalPayload[] ?? [.. e.Signals],
                    e.FirstSignal,
                    e.FirstPosition,
                    e.AtUnixMs))
                .ToArray();

            snapshot = new PersistedBrainOutbox(
                _signals.BatchSequence,
                _signals.Position,
                marks,
                trimmed,
                held,
                [.. _subscriptionOwners],
                Records: null);
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(snapshot, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        var sealedBytes = SealingBrainRecordStore.SealBytes(json, key, OutboxAeadContext(Brain.Value));
        var envelope = new StoredNeuronRecord
        {
            Bytes = sealedBytes,
            Version = snapshot.Sequence,
            StateType = "brain.outbox",
        };
        var state = new GrainState<StoredNeuronRecord>(envelope)
        {
            ETag = _outboxETag,
            RecordExists = _outboxExists,
        };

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

    private void EnforceCapacityBoundLocked()
    {
        while (_signals.HeldEntries.Count > MaxHeldEntries)
        {
            var oldest = _signals.HeldEntries[0];
            var dropEndSeq = oldest.FirstSignal + oldest.Signals.Count - 1;
            var dropEndPos = oldest.FirstPosition + oldest.Signals.Count - 1;
            _signals.Trim(oldest.Publisher, dropEndSeq, dropEndPos);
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
        Interlocked.Exchange(ref _signalBytes, total);
    }

    private long BrainWideFloorLocked()
        => _signals.HeldEntries.Count == 0
            ? _signals.Position
            : Math.Max(0, _signals.HeldEntries[0].FirstPosition - 1);

    private long CountSignalsNewerThan(string publisher, DateTimeOffset cutoff)
    {
        var cutoffMs = cutoff.ToUnixTimeMilliseconds();
        lock (_signalLock)
        {
            long count = 0;
            foreach (var entry in _signals.HeldEntries)
            {
                if (string.Equals(entry.Publisher, publisher, StringComparison.Ordinal) && entry.AtUnixMs > cutoffMs)
                {
                    count += entry.Signals.Count;
                }
            }
            return count;
        }
    }

    private void TryFoldSubscriptions(string ownerGrainId, ReadOnlyMemory<byte> bytes, StateChange change)
    {
        var candidate = SynapseObservation.SubscriberOf(ownerGrainId)
            ?? (ownerGrainId.StartsWith(HeldSynapses.OwnerPrefix, StringComparison.Ordinal)
                ? ownerGrainId[HeldSynapses.OwnerPrefix.Length..]
                : ownerGrainId);
        if (NeuronId.TryParse(candidate, out var subscriberId))
        {
            _subscriptions.Fold(subscriberId, bytes, change, owner: ownerGrainId);
        }
    }

    public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct = default)
        => ReadPublisherSignalsAsync(publisher, since, limit, keepUnknown: false, ct);

    public Task<SignalPage> Read(long since, int limit, CancellationToken ct = default)
        => ReadBrainSignalsAsync(since, limit, keepUnknown: false, ct);

    internal async Task<SignalPage> ReadBrainSignalsAsync(long since, int limit, bool keepUnknown, CancellationToken ct)
    {
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        lock (_signalLock)
        {
            var floor = BrainWideFloorLocked();
            var list = new List<JournaledSignal>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (!NeuronId.TryParse(entry.Publisher, out var pubId)) { continue; }
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    var pos = entry.FirstPosition + i;
                    if (pos <= since) { continue; }
                    var sig = DecodeOrUnknown(entry.Signals[i]);
                    if (!keepUnknown && sig is UnknownSignal) { continue; }
                    list.Add(new JournaledSignal(
                        pubId,
                        pos,
                        sig,
                        DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs),
                        entry.Signals[i].TraceId,
                        entry.Signals[i].CausationId));
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }
            return new SignalPage(floor, _signals.Position, list);
        }
    }

    internal async Task<SignalPage> ReadPublisherSignalsAsync(NeuronId publisher, long since, int limit, bool keepUnknown, CancellationToken ct)
    {
        SignalPage.CheckLimit(limit);
        if (publisher.Brain != Brain)
        {
            throw new UnauthorizedAccessException($"Neuron {publisher} is not in brain {Brain}.");
        }
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        lock (_signalLock)
        {
            var pub = publisher.ToString();
            var mark = _signals.Marks.GetValueOrDefault(pub);
            var list = new List<JournaledSignal>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (!string.Equals(entry.Publisher, pub, StringComparison.Ordinal)) { continue; }
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    var seq = entry.FirstSignal + i;
                    if (seq <= since) { continue; }
                    var sig = DecodeOrUnknown(entry.Signals[i]);
                    if (!keepUnknown && sig is UnknownSignal) { continue; }
                    list.Add(new JournaledSignal(
                        publisher,
                        seq,
                        sig,
                        DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs),
                        entry.Signals[i].TraceId,
                        entry.Signals[i].CausationId));
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }
            return new SignalPage(mark.Floor, mark.Last, list);
        }
    }

    public async Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(traceId);
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        lock (_signalLock)
        {
            var floor = BrainWideFloorLocked();
            var list = new List<JournaledSignal>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (!NeuronId.TryParse(entry.Publisher, out var pubId)) { continue; }
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    var pos = entry.FirstPosition + i;
                    if (pos <= since || !string.Equals(entry.Signals[i].TraceId, traceId, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    var sig = DecodeOrUnknown(entry.Signals[i]);
                    if (sig is not UnknownSignal)
                    {
                        list.Add(new JournaledSignal(
                            pubId,
                            pos,
                            sig,
                            DateTimeOffset.FromUnixTimeMilliseconds(entry.AtUnixMs),
                            entry.Signals[i].TraceId,
                            entry.Signals[i].CausationId));
                    }
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }
            return new SignalPage(floor, _signals.Position, list);
        }
    }

    public IAsyncEnumerable<JournaledSignal> Watch(long since, CancellationToken ct = default)
        => SignalTail.Poll(
            (after, limit, token) => ReadBrainSignalsAsync(after, limit, keepUnknown: true, token),
            since,
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromSeconds(1),
            ct,
            () => { lock (_signalLock) { return _appended.Task; } },
            (wait, token) => Task.Delay(wait, _time, token));

    internal StoredSlice ReadStoredBrainSlice(long since, int limit)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            var floor = BrainWideFloorLocked();
            var list = new List<StoredSignal>();
            foreach (var entry in _signals.HeldEntries)
            {
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    var pos = entry.FirstPosition + i;
                    if (pos <= since) { continue; }
                    list.Add(new StoredSignal(entry.Publisher, entry.FirstSignal + i, pos, entry.AtUnixMs, entry.Signals[i]));
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }
            return new StoredSlice(floor, _signals.Position, [.. list]);
        }
    }

    internal StoredSlice ReadStoredPublisherSlice(string publisher, long since, int limit)
    {
        EnsureLoadedSync();
        lock (_signalLock)
        {
            var mark = _signals.Marks.GetValueOrDefault(publisher);
            var list = new List<StoredSignal>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (!string.Equals(entry.Publisher, publisher, StringComparison.Ordinal)) { continue; }
                for (var i = 0; i < entry.Signals.Count; i++)
                {
                    var seq = entry.FirstSignal + i;
                    if (seq <= since) { continue; }
                    list.Add(new StoredSignal(entry.Publisher, seq, entry.FirstPosition + i, entry.AtUnixMs, entry.Signals[i]));
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }
            return new StoredSlice(mark.Floor, mark.Last, [.. list]);
        }
    }

    internal static string GrainOwnerKey(NeuronId id) => SealingBrainRecordStore.GrainOwnerKey(id);

    private GrainId OutboxGrainId() => GrainId.Create("brain.journal", Brain.Value);

    private static string OutboxAeadContext(string brainId) => $"brain-outbox|{brainId}";

    private Signal DecodeOrUnknown(JournaledSignalPayload payload)
        => _payloads.Types.TryResolve(payload.Type, out _)
            ? _payloads.DecodeSignal(payload)
            : new UnknownSignal(payload.Type) { Json = payload.Json };

    public void Dispose() => _outboxGate.Dispose();
}

/// <summary>
/// Journaled signal whose alias is not compiled into the current <see cref="SignalTypeMap"/>.
/// </summary>
internal sealed record UnknownSignal(string Type) : Signal, IUntypedSignal
{
    public byte[]? Json { get; init; }
    public string Alias => Type;
    public JsonElement Payload => JsonSerializer.Deserialize<JsonElement>(Json ?? "null"u8.ToArray());
    public bool Equals(UnknownSignal? other) => other is not null && string.Equals(Type, other.Type, StringComparison.Ordinal);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Type);
}
