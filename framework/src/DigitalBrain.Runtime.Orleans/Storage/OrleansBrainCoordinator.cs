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
    internal const string StreamProviderName = "BrainStreams";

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

/// <summary>
/// Implements <see cref="IBrainJournal"/> and <see cref="IJournalView"/> by composing the pure DDD
/// <see cref="Journal{TSignal}"/> domain aggregate over official Orleans <see cref="IGrainStorage"/>.
/// </summary>
internal sealed class OrleansBrainJournal : IBrainJournal, IJournalView, IDisposable
{
    private const int MaxHeldEntries = 4_096;
    private const string OutboxStateName = "db._outbox";

    private readonly OrleansBrainCoordinator _coordinator;
    private readonly JournalPayloads _payloads;
    private readonly TimeProvider _time;
    private readonly IRetentionPolicy _retention;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _recordGates = new(StringComparer.Ordinal);
    private readonly Lock _domainLock = new();
    private readonly Journal<JournaledSignalPayload> _domain = new();
    private readonly SubscriptionIndex _subscriptions = new();
    private readonly Dictionary<string, CachedRecord> _recordCache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _subscriptionOwners = new(StringComparer.Ordinal);

    private volatile bool _loaded;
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
    }

    public BrainId Brain { get; }

    public JournalPayloads Payloads => _payloads;

    public DigitalBrain.Kernel.Fanout? Fanout { get; set; }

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
            lock (_domainLock) { return new Position(_domain.Position); }
        }
    }

    public Position FloorOf(NeuronId? publisher)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            return publisher is { } p
                ? new Position(_domain.FloorOf(p.ToString()))
                : new Position(BrainWideFloorLocked());
        }
    }

    public Position LastOf(NeuronId publisher)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            return new Position(_domain.LastPositionOf(publisher.ToString()));
        }
    }

    public IEnumerable<AliasMark> Marks(NeuronId? publisher)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            var pubFilter = publisher?.ToString();
            var map = new Dictionary<(string Publisher, string Alias), Position>();
            foreach (var entry in _domain.HeldEntries)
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
        lock (_domainLock)
        {
            return _domain.SequenceAt(publisher.ToString(), position.Value);
        }
    }

    internal Position PositionAt(NeuronId publisher, long sequence)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            var pos = _domain.PositionAt(publisher.ToString(), sequence);
            return pos > 0 ? new Position(pos) : new Position(_domain.Position);
        }
    }

    public async Task<JournalPage> ReadAfter(Position after, NeuronId? publisher, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        lock (_domainLock)
        {
            var pubFilter = publisher?.ToString();
            var floor = publisher is { } p
                ? new Position(_domain.FloorOf(p.ToString()))
                : new Position(BrainWideFloorLocked());
            var last = publisher is { } p2
                ? new Position(_domain.LastPositionOf(p2.ToString()))
                : new Position(_domain.Position);

            var list = new List<PositionedSignal>();
            foreach (var entry in _domain.HeldEntries)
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

    private SemaphoreSlim GetRecordGate(string cacheKey)
        => _recordGates.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));

    internal async Task<StoredNeuronRecord?> ReadRawRecordAsync(string ownerGrainId, string stateName, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);

        var cacheKey = CacheKey(ownerGrainId, stateName);
        lock (_domainLock)
        {
            if (_recordCache.TryGetValue(cacheKey, out var fast))
            {
                return fast.Exists ? fast.ToStored() : null;
            }
        }

        var recordGate = GetRecordGate(cacheKey);
        await recordGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
            var loaded = await EnsureRecordLoadedLockedAsync(store, key, ownerGrainId, stateName).ConfigureAwait(false);
            return loaded.Exists ? loaded.ToStored() : null;
        }
        finally
        {
            recordGate.Release();
        }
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

    internal async Task<(long Sequence, long FirstSignal, long FirstPosition, long LastSignal, long LastPosition, DateTimeOffset At)> AppendRawAsync(
        string ownerGrainId,
        RecordWrite? state,
        RecordWrite? side,
        string publisher,
        JournaledSignalPayload[] signals,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);

        var now = _time.GetUtcNow();
        var atUnixMs = now.ToUnixTimeMilliseconds();
        TaskCompletionSource? wake = null;
        JournalEntry<JournaledSignalPayload> decided;
        long lastSignal;
        long lastPos;

        // Fast concurrent path for state-only Store(next) commits on ordinary data/state neurons:
        // serialize only per (ownerGrainId, stateName) key so N distinct grains write their Azure Blob / Azurite records in parallel!
        if (state is not null
            && side is null
            && signals.Length == 0
            && state.Name != DigitalBrain.Kernel.Subscriptions.RecordName
            && _outboxExists)
        {
            var cacheKey = CacheKey(ownerGrainId, state.Name);
            var recordGate = GetRecordGate(cacheKey);
            await recordGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var store = _coordinator.ResolveBackingStore(Brain.Value);
                var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
                var currentState = await EnsureRecordLoadedLockedAsync(store, key, ownerGrainId, state.Name).ConfigureAwait(false);

                lock (_domainLock)
                {
                    CheckExpectedVersion(ownerGrainId, state, currentState);
                    decided = _domain.Decide(ownerGrainId, state, null, "", [], atUnixMs);
                    _domain.Apply(decided);
                }

                string? nextStateETag;
                try
                {
                    nextStateETag = await PersistRecordToStoreAsync(store, key, ownerGrainId, state, decided.Sequence, currentState).ConfigureAwait(false);
                }
                catch
                {
                    lock (_domainLock)
                    {
                        _recordCache.Remove(cacheKey);
                        if (currentState.Exists)
                        {
                            SeedDomainRecordLocked(ownerGrainId, state.Name, currentState);
                        }
                        else
                        {
                            _domain.ClearRecord(ownerGrainId, state.Name);
                        }
                    }
                    throw;
                }

                var dummyDirty = false;
                lock (_domainLock)
                {
                    UpdateCacheAndSubscriptionsLocked(ownerGrainId, state, decided.Sequence, nextStateETag, ref dummyDirty);
                    lastPos = _domain.Position;
                    lastSignal = string.IsNullOrEmpty(publisher) ? 0 : _domain.LastOf(publisher);
                }

                return (decided.Sequence, decided.FirstSignal, decided.FirstPosition, lastSignal, lastPos, now);
            }
            finally
            {
                recordGate.Release();
            }
        }

        SemaphoreSlim? stateGate = state is not null ? GetRecordGate(CacheKey(ownerGrainId, state.Name)) : null;
        SemaphoreSlim? sideGate = side is not null ? GetRecordGate(CacheKey(ownerGrainId, side.Name)) : null;
        if (ReferenceEquals(stateGate, sideGate)) { sideGate = null; }

        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (stateGate is not null) { await stateGate.WaitAsync(ct).ConfigureAwait(false); }
            try
            {
                if (sideGate is not null) { await sideGate.WaitAsync(ct).ConfigureAwait(false); }
                try
                {
                    var store = _coordinator.ResolveBackingStore(Brain.Value);
                    var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);

                    CachedRecord? currentState = state is not null
                        ? await EnsureRecordLoadedLockedAsync(store, key, ownerGrainId, state.Name).ConfigureAwait(false)
                        : null;
                    CachedRecord? currentSide = side is not null
                        ? await EnsureRecordLoadedLockedAsync(store, key, ownerGrainId, side.Name).ConfigureAwait(false)
                        : null;

                    // Validate optimistic concurrency and compute sequence/positions via pure DDD aggregate BEFORE mutating storage!
                    lock (_domainLock)
                    {
                        CheckExpectedVersion(ownerGrainId, state, currentState);
                        CheckExpectedVersion(ownerGrainId, side, currentSide);
                        decided = _domain.Decide(ownerGrainId, state, side, publisher, signals, atUnixMs);
                    }

                    var outboxDirty = signals.Length > 0;

                    string? nextStateETag = currentState?.ETag;
                    if (state is not null)
                    {
                        nextStateETag = await PersistRecordToStoreAsync(store, key, ownerGrainId, state, decided.Sequence, currentState!).ConfigureAwait(false);
                    }

                    string? nextSideETag = currentSide?.ETag;
                    if (side is not null)
                    {
                        nextSideETag = await PersistRecordToStoreAsync(store, key, ownerGrainId, side, decided.Sequence, currentSide!).ConfigureAwait(false);
                    }

                    lock (_domainLock)
                    {
                        _domain.Apply(decided);

                        if (state is not null)
                        {
                            UpdateCacheAndSubscriptionsLocked(ownerGrainId, state, decided.Sequence, nextStateETag, ref outboxDirty);
                        }
                        if (side is not null)
                        {
                            UpdateCacheAndSubscriptionsLocked(ownerGrainId, side, decided.Sequence, nextSideETag, ref outboxDirty);
                        }

                        if (signals.Length > 0)
                        {
                            EnforceCapacityBoundLocked();
                            RecalculateSignalBytesLocked();
                            wake = _appended;
                            _appended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            lastSignal = decided.FirstSignal + signals.Length - 1;
                            lastPos = decided.FirstPosition + signals.Length - 1;
                        }
                        else
                        {
                            lastPos = _domain.Position;
                            lastSignal = string.IsNullOrEmpty(publisher) ? 0 : _domain.LastOf(publisher);
                        }
                    }

                    if (outboxDirty || !_outboxExists)
                    {
                        await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
                    }
                }
                finally
                {
                    sideGate?.Release();
                }
            }
            finally
            {
                stateGate?.Release();
            }
        }
        finally
        {
            _writeGate.Release();
        }

        wake?.TrySetResult();
        return (decided.Sequence, decided.FirstSignal, decided.FirstPosition, lastSignal, lastPos, now);
    }

    public async Task CheckpointAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);

        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            KeyValuePair<string, PublisherRange>[] publishers;
            lock (_domainLock)
            {
                publishers = [.. _domain.SnapshotMarks()];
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

                lock (_domainLock)
                {
                    var floorPos = _domain.PositionAt(pub, floorSeq);
                    if (floorPos <= 0)
                    {
                        floorPos = Math.Max(_domain.FloorOf(pub), floorSeq >= range.Last ? range.LastPosition : 0);
                    }
                    _domain.Trim(pub, floorSeq, floorPos);
                    changed = true;
                }
            }

            if (changed)
            {
                lock (_domainLock)
                {
                    RecalculateSignalBytesLocked();
                }
                var store = _coordinator.ResolveBackingStore(Brain.Value);
                var key = await _coordinator.TryGetEncryptionKeyAsync(Brain.Value, store, ct).ConfigureAwait(false);
                await PersistOutboxLockedAsync(store, key).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    internal async Task PromoteToDurableAsync(
        LocalMemoryGrainStorage ephemeral,
        IGrainStorage durable,
        byte[]? encryptionKey,
        CancellationToken ct)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ephemeral.CopyAllToAsync(
                durable,
                (rawGrain, stateName, stored) => SealPromotedRecord(Brain.Value, rawGrain, stateName, stored, encryptionKey),
                ct).ConfigureAwait(false);

            // Re-persist outbox directly to durable store with fresh ETag and AEAD key.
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
        }
        finally
        {
            _writeGate.Release();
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
            : RecordAeadContext(brainId, rawGrain, stateName.StartsWith("db.", StringComparison.Ordinal) ? stateName[3..] : stateName);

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

        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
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
                var rawOutbox = OpenBytes(outboxState.State.Bytes, key, OutboxAeadContext(Brain.Value));
                persisted = JsonSerializer.Deserialize(rawOutbox, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
            }

            var loadedRecords = new Dictionary<string, Dictionary<string, JournalRecord>>(StringComparer.Ordinal);
            var migratedLegacyRecords = false;
            var maxDiscoveredVersion = persisted?.Sequence ?? 0;
            if (persisted is not null)
            {
                if (persisted.Records is { Length: > 0 } embeddedRecords)
                {
                    foreach (var ownerGroup in embeddedRecords)
                    {
                        if (string.IsNullOrWhiteSpace(ownerGroup.Owner) || ownerGroup.Records is not { Length: > 0 }) { continue; }
                        var ownerDict = new Dictionary<string, JournalRecord>(StringComparer.Ordinal);
                        loadedRecords[ownerGroup.Owner] = ownerDict;
                        foreach (var rec in ownerGroup.Records)
                        {
                            // Migrate legacy outbox-embedded records to their own per-neuron IGrainStorage keys if not already newer in storage.
                            var storedRec = await ReadRecordFromStoreAsync(store, key, ownerGroup.Owner, rec.Name).ConfigureAwait(false);
                            CachedRecord effective;
                            if (storedRec.Exists && storedRec.Version >= rec.Version)
                            {
                                effective = storedRec;
                            }
                            else
                            {
                                var write = new RecordWrite(rec.Name, StateChange.Write, rec.Bytes, Expected: null, rec.StateType);
                                var migratedEtag = await PersistRecordToStoreAsync(store, key, ownerGroup.Owner, write, rec.Version, storedRec).ConfigureAwait(false);
                                effective = new CachedRecord(true, rec.Bytes, rec.Version, rec.StateType, migratedEtag);
                            }

                            migratedLegacyRecords = true;
                            if (effective.Version > maxDiscoveredVersion) { maxDiscoveredVersion = effective.Version; }
                            ownerDict[rec.Name] = new JournalRecord(effective.Bytes, effective.Version, effective.StateType);
                            _recordCache[CacheKey(ownerGroup.Owner, rec.Name)] = effective;
                            if (rec.Name == DigitalBrain.Kernel.Subscriptions.RecordName)
                            {
                                _subscriptionOwners.Add(ownerGroup.Owner);
                                TryFoldSubscriptions(ownerGroup.Owner, effective.Bytes, StateChange.Write);
                            }
                        }
                    }
                }

                foreach (var owner in persisted.SubscriptionOwners ?? [])
                {
                    if (string.IsNullOrWhiteSpace(owner) || _recordCache.ContainsKey(CacheKey(owner, DigitalBrain.Kernel.Subscriptions.RecordName)))
                    {
                        continue;
                    }
                    var cached = await ReadRecordFromStoreAsync(store, key, owner, DigitalBrain.Kernel.Subscriptions.RecordName).ConfigureAwait(false);
                    _recordCache[CacheKey(owner, DigitalBrain.Kernel.Subscriptions.RecordName)] = cached;
                    if (cached.Exists)
                    {
                        if (cached.Version > maxDiscoveredVersion) { maxDiscoveredVersion = cached.Version; }
                        _subscriptionOwners.Add(owner);
                        if (!loadedRecords.TryGetValue(owner, out var ownerDict))
                        {
                            loadedRecords[owner] = ownerDict = new Dictionary<string, JournalRecord>(StringComparer.Ordinal);
                        }
                        ownerDict[DigitalBrain.Kernel.Subscriptions.RecordName] = new(cached.Bytes, cached.Version, cached.StateType);
                        TryFoldSubscriptions(owner, cached.Bytes, StateChange.Write);
                    }
                }
            }

            lock (_domainLock)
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

                    var held = (persisted.Held ?? []).Select(static b => new JournalEntry<JournaledSignalPayload>(
                        b.Sequence,
                        "",
                        null,
                        null,
                        b.Publisher,
                        b.Signals,
                        b.FirstSignal,
                        b.FirstPosition,
                        b.AtUnixMs));

                    var trimmed = (persisted.Trimmed ?? []).Select(static t =>
                        new TrimmedRange(t.Publisher, t.FirstPosition, t.LastPosition, t.FirstSignal, t.LastSignal));

                    _domain.Restore(Math.Max(persisted.Sequence, maxDiscoveredVersion), persisted.Position, loadedRecords, marks, held, trimmed, floors);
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
            _writeGate.Release();
        }
    }

    private void EnsureLoadedSync()
    {
        if (!_loaded)
        {
            EnsureLoadedAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    private async Task<CachedRecord> EnsureRecordLoadedLockedAsync(
        IGrainStorage store,
        byte[]? key,
        string ownerGrainId,
        string stateName)
    {
        var cacheKey = CacheKey(ownerGrainId, stateName);
        lock (_domainLock)
        {
            if (_recordCache.TryGetValue(cacheKey, out var existing))
            {
                return existing;
            }
        }

        var loaded = await ReadRecordFromStoreAsync(store, key, ownerGrainId, stateName).ConfigureAwait(false);
        lock (_domainLock)
        {
            _recordCache[cacheKey] = loaded;
            if (loaded.Exists)
            {
                SeedDomainRecordLocked(ownerGrainId, stateName, loaded);
                if (stateName == DigitalBrain.Kernel.Subscriptions.RecordName)
                {
                    _subscriptionOwners.Add(ownerGrainId);
                    TryFoldSubscriptions(ownerGrainId, loaded.Bytes, StateChange.Write);
                }
            }
        }
        return loaded;
    }

    private void SeedDomainRecordLocked(string ownerGrainId, string stateName, CachedRecord loaded)
        => _domain.SeedRecord(ownerGrainId, stateName, new JournalRecord(loaded.Bytes, loaded.Version, loaded.StateType));

    private async Task<CachedRecord> ReadRecordFromStoreAsync(
        IGrainStorage store,
        byte[]? key,
        string ownerGrainId,
        string stateName)
    {
        var grainId = ParseOrCreateGrainId(ownerGrainId);
        var probe = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
        await store.ReadStateAsync(StorageStateName(stateName), grainId, probe).ConfigureAwait(false);
        if (!probe.RecordExists || probe.State is null || (probe.State.Version == 0 && probe.State.Bytes.Length == 0))
        {
            return new CachedRecord(false, [], 0, null, probe.ETag);
        }

        var unsealed = OpenBytes(probe.State.Bytes, key, RecordAeadContext(Brain.Value, grainId.ToString(), stateName));
        return new CachedRecord(true, unsealed, probe.State.Version, probe.State.StateType, probe.ETag);
    }

    private async Task<string?> PersistRecordToStoreAsync(
        IGrainStorage store,
        byte[]? key,
        string ownerGrainId,
        RecordWrite write,
        long nextVersion,
        CachedRecord current)
    {
        var grainId = ParseOrCreateGrainId(ownerGrainId);
        var storageName = StorageStateName(write.Name);

        if (write.Change == StateChange.Clear)
        {
            if (current.Exists)
            {
                var clearState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord())
                {
                    ETag = current.ETag,
                    RecordExists = true,
                };
                await store.ClearStateAsync(storageName, grainId, clearState).ConfigureAwait(false);
            }
            return null;
        }

        var plaintext = write.Bytes.ToArray();
        var storedBytes = SealBytes(plaintext, key, RecordAeadContext(Brain.Value, grainId.ToString(), write.Name));
        var envelope = new StoredNeuronRecord
        {
            Bytes = storedBytes,
            Version = nextVersion,
            StateType = write.Type,
        };
        var writeState = new GrainState<StoredNeuronRecord>(envelope)
        {
            ETag = current.ETag,
            RecordExists = current.Exists,
        };

        try
        {
            await store.WriteStateAsync(storageName, grainId, writeState).ConfigureAwait(false);
            return writeState.ETag;
        }
        catch (InconsistentStateException)
        {
            lock (_domainLock)
            {
                _recordCache.Remove(CacheKey(ownerGrainId, write.Name));
            }
            throw;
        }
    }

    private void UpdateCacheAndSubscriptionsLocked(
        string ownerGrainId,
        RecordWrite write,
        long version,
        string? etag,
        ref bool outboxDirty)
    {
        var cacheKey = CacheKey(ownerGrainId, write.Name);
        if (write.Change == StateChange.Clear)
        {
            _recordCache[cacheKey] = new CachedRecord(false, [], 0, null, null);
            if (write.Name == DigitalBrain.Kernel.Subscriptions.RecordName)
            {
                if (_subscriptionOwners.Remove(ownerGrainId)) { outboxDirty = true; }
                TryFoldSubscriptions(ownerGrainId, ReadOnlyMemory<byte>.Empty, StateChange.Clear);
            }
            return;
        }

        var bytes = write.Bytes.ToArray();
        _recordCache[cacheKey] = new CachedRecord(true, bytes, version, write.Type, etag);
        if (write.Name == DigitalBrain.Kernel.Subscriptions.RecordName)
        {
            if (_subscriptionOwners.Add(ownerGrainId)) { outboxDirty = true; }
            TryFoldSubscriptions(ownerGrainId, bytes, StateChange.Write);
        }
    }

    private async Task PersistOutboxLockedAsync(IGrainStorage store, byte[]? key)
    {
        PersistedBrainOutbox snapshot;
        lock (_domainLock)
        {
            var floors = _domain.SnapshotFloors();
            var marks = _domain.SnapshotMarks()
                .Select(kv => new PersistedPublisherMark(
                    kv.Key,
                    kv.Value.Floor,
                    floors.GetValueOrDefault(kv.Key, 0),
                    kv.Value.Last,
                    kv.Value.LastPosition))
                .ToArray();

            var trimmed = _domain.TrimmedRanges
                .TakeLast(MaxHeldEntries)
                .Select(static t => new PersistedTrimmedRange(t.Publisher, t.FirstPosition, t.LastPosition, t.FirstSignal, t.LastSignal))
                .ToArray();

            var held = _domain.HeldEntries
                .Select(static e => new PersistedHeldBatch(
                    e.Sequence,
                    e.Publisher,
                    e.Signals as JournaledSignalPayload[] ?? [.. e.Signals],
                    e.FirstSignal,
                    e.FirstPosition,
                    e.AtUnixMs))
                .ToArray();

            snapshot = new PersistedBrainOutbox(
                _domain.Sequence,
                _domain.Position,
                marks,
                trimmed,
                held,
                [.. _subscriptionOwners],
                Records: null);
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(snapshot, BrainOutboxJsonContext.Default.PersistedBrainOutbox);
        var sealedBytes = SealBytes(json, key, OutboxAeadContext(Brain.Value));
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

    private static void CheckExpectedVersion(string owner, RecordWrite? write, CachedRecord? current)
    {
        if (write is null) { return; }
        long? stored = current is { Exists: true } ? current.Version : null;
        if (stored != write.Expected)
        {
            throw new StaleVersionException(owner, write.Name, stored, write.Expected);
        }
    }

    private void EnforceCapacityBoundLocked()
    {
        while (_domain.HeldEntries.Count > MaxHeldEntries)
        {
            var oldest = _domain.HeldEntries[0];
            var dropEndSeq = oldest.FirstSignal + oldest.Signals.Count - 1;
            var dropEndPos = oldest.FirstPosition + oldest.Signals.Count - 1;
            _domain.Trim(oldest.Publisher, dropEndSeq, dropEndPos);
        }
    }

    private void RecalculateSignalBytesLocked()
    {
        long total = 0;
        foreach (var entry in _domain.HeldEntries)
        {
            for (var i = 0; i < entry.Signals.Count; i++)
            {
                total += entry.Signals[i].Json.Length + entry.Signals[i].Type.Length;
            }
        }
        Interlocked.Exchange(ref _signalBytes, total);
    }

    private long BrainWideFloorLocked()
        => _domain.HeldEntries.Count == 0
            ? _domain.Position
            : Math.Max(0, _domain.HeldEntries[0].FirstPosition - 1);

    private long CountSignalsNewerThan(string publisher, DateTimeOffset cutoff)
    {
        var cutoffMs = cutoff.ToUnixTimeMilliseconds();
        lock (_domainLock)
        {
            long count = 0;
            foreach (var entry in _domain.HeldEntries)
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
        lock (_domainLock)
        {
            var floor = BrainWideFloorLocked();
            var list = new List<JournaledSignal>();
            foreach (var entry in _domain.HeldEntries)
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
            return new SignalPage(floor, _domain.Position, list);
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
        lock (_domainLock)
        {
            var pub = publisher.ToString();
            var mark = _domain.Marks.GetValueOrDefault(pub);
            var list = new List<JournaledSignal>();
            foreach (var entry in _domain.HeldEntries)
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
        lock (_domainLock)
        {
            var floor = BrainWideFloorLocked();
            var list = new List<JournaledSignal>();
            foreach (var entry in _domain.HeldEntries)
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
            return new SignalPage(floor, _domain.Position, list);
        }
    }

    public IAsyncEnumerable<JournaledSignal> Watch(long since, CancellationToken ct = default)
        => SignalTail.Poll(
            (after, limit, token) => ReadBrainSignalsAsync(after, limit, keepUnknown: true, token),
            since,
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromSeconds(1),
            ct,
            () => { lock (_domainLock) { return _appended.Task; } },
            (wait, token) => Task.Delay(wait, _time, token));

    internal StoredSlice ReadStoredBrainSlice(long since, int limit)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            var floor = BrainWideFloorLocked();
            var list = new List<StoredSignal>();
            foreach (var entry in _domain.HeldEntries)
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
            return new StoredSlice(floor, _domain.Position, [.. list]);
        }
    }

    internal StoredSlice ReadStoredPublisherSlice(string publisher, long since, int limit)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            var mark = _domain.Marks.GetValueOrDefault(publisher);
            var list = new List<StoredSignal>();
            foreach (var entry in _domain.HeldEntries)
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

    internal JournalRecord? TryGetCachedRecord(string ownerGrainId, string stateName)
    {
        EnsureLoadedSync();
        lock (_domainLock)
        {
            return _recordCache.TryGetValue(CacheKey(ownerGrainId, stateName), out var rec) && rec.Exists
                ? new JournalRecord(rec.Bytes, rec.Version, rec.StateType)
                : null;
        }
    }

    private GrainId OutboxGrainId() => GrainId.Create("brain.journal", Brain.Value);

    private static string OutboxAeadContext(string brainId) => $"brain-outbox|{brainId}";

    private static string RecordAeadContext(string brainId, string canonicalGrainId, string stateName)
        => $"brain-record|{brainId}|{canonicalGrainId}|{stateName}";

    private static byte[] SealBytes(byte[] plaintext, byte[]? key, string context)
        => key is not null && plaintext.Length > 0 ? Aead.Seal(key, context, plaintext) : plaintext;

    private static byte[] OpenBytes(byte[] stored, byte[]? key, string context)
        => key is not null && Aead.IsVersioned(stored) ? Aead.Open(key, context, stored) : stored;

    private Signal DecodeOrUnknown(JournaledSignalPayload payload)
        => _payloads.Types.TryResolve(payload.Type, out _)
            ? _payloads.DecodeSignal(payload)
            : new UnknownSignal(payload.Type) { Json = payload.Json };

    internal static string GrainOwnerKey(NeuronId id) => $"neuron.host/{id}";

    private static string CacheKey(string ownerGrainId, string stateName) => $"{ownerGrainId}|{stateName}";

    private static string StorageStateName(string name) => $"db.{name}";

    private static GrainId ParseOrCreateGrainId(string raw)
    {
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash < raw.Length - 1)
        {
            var prefix = raw[..slash];
            if (prefix is "neuron" or "neuron.host" or "neuron.host.reentrant" or "neuron.host.stateless" or "synapse.held" or "brain.journal")
            {
                return GrainId.Create(prefix, raw[(slash + 1)..]);
            }
        }
        return GrainId.Create("neuron.record", raw);
    }

    private sealed record CachedRecord(bool Exists, byte[] Bytes, long Version, string? StateType, string? ETag)
    {
        public StoredNeuronRecord ToStored() => new() { Bytes = Bytes, Version = Version, StateType = StateType };
    }

    public void Dispose() => _writeGate.Dispose();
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
