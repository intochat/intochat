using System.Collections.Concurrent;
using System.Globalization;
using DigitalBrain.Brains;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Synapses;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Orleans.BroadcastChannel;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Storage;

/// <summary>
/// Per-brain runtime coordinator backed by official Orleans <see cref="IGrainStorage"/> for durable state/cursors
/// and <see cref="Orleans.BroadcastChannel"/> + bounded in-memory ring buffers for signal delivery and SSE tails.
/// Replaces the retired custom <c>BrainLog</c> ("DBLG") binary segment store and its per-brain writer locks.
/// </summary>
internal sealed class OrleansBrainCoordinator : IBrainResidencyStorage
{
    internal const string BroadcastProviderName = "BrainUi";
    internal const string StreamProviderName = "BrainStreams";

    private readonly IServiceProvider _services;
    private readonly RuntimeOptions _runtime;
    private readonly JournalPayloads _payloads;
    private readonly TimeProvider _time;
    private readonly IRetentionPolicy _retention;
    private readonly IBrainResidencyRegistry? _residency;
    private readonly ConcurrentDictionary<string, OrleansBrainJournal> _journals = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LocalMemoryGrainStorage> _ephemeralStores = new(StringComparer.Ordinal);

    internal Action<OrleansBrainJournal>? OnJournalCreated { get; set; }

    public OrleansBrainCoordinator(
        IServiceProvider services,
        RuntimeOptions runtime,
        JournalPayloads payloads,
        TimeProvider time,
        IRetentionPolicy retention,
        IBrainResidencyRegistry? residency = null)
    {
        _services = services;
        _runtime = runtime;
        _payloads = payloads;
        _time = time;
        _retention = retention;
        _residency = residency;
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

        // Resolve the topology's primary platform IGrainStorage (AzureBlobGrainStorage on Azurite/Azure, AdoNet Postgres, or LocalFile/Memory in unit hosts).
        return _services.GetKeyedService<IGrainStorage>(_runtime.PlatformGrainStorage)
            ?? throw new InvalidOperationException($"Grain store '{_runtime.PlatformGrainStorage}' is not registered.");
    }

    public async Task PromoteAsync(string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (!_ephemeralStores.TryRemove(brainId, out var ephemeral))
        {
            return;
        }

        var durable = _services.GetKeyedService<IGrainStorage>(_runtime.PlatformGrainStorage)
            ?? throw new InvalidOperationException($"Grain store '{_runtime.PlatformGrainStorage}' is not registered.");
        await ephemeral.CopyAllToAsync(durable, ct).ConfigureAwait(false);
    }

    public Task EvictAsync(string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (_residency is not null && !_residency.TryGetEphemeral(brainId, out _))
        {
            return Task.CompletedTask;
        }

        _ephemeralStores.TryRemove(brainId, out _);
        _journals.TryRemove(brainId, out _);
        return Task.CompletedTask;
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
/// Envelope stored in official Orleans <see cref="IGrainStorage"/> for each neuron state or cursor record.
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

/// <summary>
/// Implements <see cref="IBrainJournal"/> and <see cref="IJournalView"/> over official Orleans <see cref="IGrainStorage"/>
/// (for state &amp; subscription cursors) and an in-memory signal ring + Orleans BroadcastChannel (for reactive delivery and SSE tail).
/// </summary>
internal sealed class OrleansBrainJournal : IBrainJournal, IJournalView
{
    private const int MaxHeldEntries = 4_096;

    private readonly OrleansBrainCoordinator _coordinator;
    private readonly JournalPayloads _payloads;
    private readonly TimeProvider _time;
    private readonly IRetentionPolicy _retention;
    private readonly Lock _gate = new();
    private readonly List<HeldEntry> _held = [];
    private readonly Dictionary<string, (long Floor, long Last, long LastPosition)> _marks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CachedRecord> _recordCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _recordLocks = new(StringComparer.Ordinal);
    private readonly SubscriptionIndex _subscriptions = new();

    private long _sequence;
    private long _position;
    private long _floorPosition;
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

    public SubscriptionIndex Subscriptions => _subscriptions;

    public long EstimatedSignalBytes => Interlocked.Read(ref _signalBytes);

    public Position Last
    {
        get { lock (_gate) { return new Position(_position); } }
    }

    public Position FloorOf(NeuronId? publisher)
    {
        lock (_gate)
        {
            if (publisher is not { } p) { return new Position(_floorPosition); }
            return new Position(_marks.TryGetValue(p.ToString(), out var mark) ? mark.Floor : 0);
        }
    }

    public Position LastOf(NeuronId publisher)
    {
        lock (_gate)
        {
            return new Position(_marks.TryGetValue(publisher.ToString(), out var mark) ? mark.LastPosition : 0);
        }
    }

    public IEnumerable<AliasMark> Marks(NeuronId? publisher)
    {
        lock (_gate)
        {
            var pubFilter = publisher?.ToString();
            var map = new Dictionary<(string Publisher, string Alias), Position>();
            foreach (var entry in _held)
            {
                if (pubFilter is not null && !string.Equals(entry.Publisher, pubFilter, StringComparison.Ordinal))
                {
                    continue;
                }
                for (var i = 0; i < entry.Signals.Length; i++)
                {
                    map[(entry.Publisher, entry.Signals[i].Type)] = new Position(entry.FirstPosition + i);
                }
            }
            return [.. map.Where(kv => NeuronId.TryParse(kv.Key.Publisher, out _))
                .Select(kv => new AliasMark(NeuronId.Parse(kv.Key.Publisher), kv.Key.Alias, kv.Value))];
        }
    }

    public long SequenceAt(NeuronId publisher, Position position)
    {
        lock (_gate)
        {
            var pub = publisher.ToString();
            long best = 0;
            foreach (var entry in _held)
            {
                if (!string.Equals(entry.Publisher, pub, StringComparison.Ordinal)) { continue; }
                for (var i = 0; i < entry.Signals.Length; i++)
                {
                    var pos = entry.FirstPosition + i;
                    if (pos <= position.Value) { best = entry.FirstSignal + i; }
                }
            }
            return best;
        }
    }

    internal Position PositionAt(NeuronId publisher, long sequence)
    {
        lock (_gate)
        {
            var pub = publisher.ToString();
            foreach (var entry in _held)
            {
                if (!string.Equals(entry.Publisher, pub, StringComparison.Ordinal)) { continue; }
                for (var i = 0; i < entry.Signals.Length; i++)
                {
                    if (entry.FirstSignal + i == sequence)
                    {
                        return new Position(entry.FirstPosition + i);
                    }
                }
            }
            return new Position(_position);
        }
    }

    public Task<JournalPage> ReadAfter(Position after, NeuronId? publisher, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var pubFilter = publisher?.ToString();
            var floor = publisher is { } p
                ? new Position(_marks.TryGetValue(p.ToString(), out var m) ? m.Floor : 0)
                : new Position(_floorPosition);
            var last = publisher is { } p2
                ? new Position(_marks.TryGetValue(p2.ToString(), out var m2) ? m2.LastPosition : 0)
                : new Position(_position);

            var list = new List<PositionedSignal>();
            foreach (var entry in _held)
            {
                if (pubFilter is not null && !string.Equals(entry.Publisher, pubFilter, StringComparison.Ordinal))
                {
                    continue;
                }
                if (!NeuronId.TryParse(entry.Publisher, out var pubId))
                {
                    continue;
                }
                for (var i = 0; i < entry.Signals.Length; i++)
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

            return Task.FromResult(new JournalPage(floor, last, list));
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
        var cacheKey = $"{ownerGrainId}|{stateName}";
        var gate = _recordLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_recordCache.TryGetValue(cacheKey, out var cached))
            {
                return cached.Exists ? cached.ToStored() : null;
            }

            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var grainState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
            await store.ReadStateAsync(StorageStateName(stateName), ParseOrCreateGrainId(ownerGrainId), grainState).ConfigureAwait(false);
            if (!grainState.RecordExists || grainState.State is null || grainState.State.Version == 0 && grainState.State.Bytes.Length == 0)
            {
                _recordCache[cacheKey] = new CachedRecord(false, [], 0, null, grainState.ETag);
                return null;
            }

            var loaded = new CachedRecord(true, grainState.State.Bytes, grainState.State.Version, grainState.State.StateType, grainState.ETag);
            _recordCache[cacheKey] = loaded;
            if (stateName == DigitalBrain.Kernel.Subscriptions.RecordName)
            {
                TryFoldSubscriptions(ownerGrainId, loaded.Bytes, StateChange.Write);
            }
            return loaded.ToStored();
        }
        finally
        {
            gate.Release();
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
        var now = _time.GetUtcNow();
        var atUnixMs = now.ToUnixTimeMilliseconds();
        var nextVersion = ReserveSequence();

        if (state is not null)
        {
            await PersistRecordWriteAsync(ownerGrainId, state, nextVersion, ct).ConfigureAwait(false);
        }

        if (side is not null)
        {
            await PersistRecordWriteAsync(ownerGrainId, side, nextVersion, ct).ConfigureAwait(false);
        }

        long firstSignal = 1;
        long firstPos = 1;
        long lastSignal = 0;
        long lastPos = 0;
        TaskCompletionSource? wake = null;

        lock (_gate)
        {
            if (signals.Length > 0)
            {
                var prev = _marks.GetValueOrDefault(publisher);
                firstSignal = prev.Last + 1;
                lastSignal = firstSignal + signals.Length - 1;
                firstPos = _position + 1;
                lastPos = firstPos + signals.Length - 1;
                _position = lastPos;
                _marks[publisher] = (prev.Floor, lastSignal, lastPos);

                var bytes = signals.Sum(static s => (long)s.Json.Length + s.Type.Length);
                Interlocked.Add(ref _signalBytes, bytes);
                _held.Add(new HeldEntry(nextVersion, publisher, signals, firstSignal, firstPos, atUnixMs, bytes));
                TrimHeldLocked();

                wake = _appended;
                _appended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            else
            {
                firstPos = _position + 1;
                lastPos = _position;
                lastSignal = string.IsNullOrEmpty(publisher) ? 0 : _marks.GetValueOrDefault(publisher).Last;
            }
        }

        wake?.TrySetResult();
        return (nextVersion, firstSignal, firstPos, lastSignal, lastPos, now);
    }

    private async Task PersistRecordWriteAsync(string ownerGrainId, RecordWrite write, long nextVersion, CancellationToken ct)
    {
        var cacheKey = $"{ownerGrainId}|{write.Name}";
        var gate = _recordLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var store = _coordinator.ResolveBackingStore(Brain.Value);
            var grainId = ParseOrCreateGrainId(ownerGrainId);
            var storageName = StorageStateName(write.Name);

            if (!_recordCache.TryGetValue(cacheKey, out var current))
            {
                var probe = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord());
                await store.ReadStateAsync(storageName, grainId, probe).ConfigureAwait(false);
                current = probe.RecordExists && probe.State is not null && (probe.State.Version != 0 || probe.State.Bytes.Length > 0)
                    ? new CachedRecord(true, probe.State.Bytes, probe.State.Version, probe.State.StateType, probe.ETag)
                    : new CachedRecord(false, [], 0, null, probe.ETag);
                _recordCache[cacheKey] = current;
            }

            long? storedVersion = current.Exists ? current.Version : null;
            if (write.Expected != storedVersion)
            {
                throw new StaleVersionException(ownerGrainId, write.Name, storedVersion, write.Expected);
            }

            if (write.Change == StateChange.Clear)
            {
                var clearState = new GrainState<StoredNeuronRecord>(new StoredNeuronRecord())
                {
                    ETag = current.ETag,
                    RecordExists = current.Exists,
                };
                if (current.Exists)
                {
                    await store.ClearStateAsync(storageName, grainId, clearState).ConfigureAwait(false);
                }
                _recordCache[cacheKey] = new CachedRecord(false, [], 0, null, null);
                if (write.Name == DigitalBrain.Kernel.Subscriptions.RecordName)
                {
                    TryFoldSubscriptions(ownerGrainId, ReadOnlyMemory<byte>.Empty, StateChange.Clear);
                }
                return;
            }

            var bytes = write.Bytes.ToArray();
            var envelope = new StoredNeuronRecord
            {
                Bytes = bytes,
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
            }
            catch (InconsistentStateException)
            {
                _recordCache.TryRemove(cacheKey, out _);
                throw;
            }

            _recordCache[cacheKey] = new CachedRecord(true, bytes, nextVersion, write.Type, writeState.ETag);
            if (write.Name == DigitalBrain.Kernel.Subscriptions.RecordName)
            {
                TryFoldSubscriptions(ownerGrainId, bytes, StateChange.Write);
            }
        }
        finally
        {
            gate.Release();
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

    private long ReserveSequence()
    {
        lock (_gate)
        {
            if (_sequence == 0)
            {
                // Monotonic across silo restarts even without scanning every grain blob.
                _sequence = Math.Max(1, _time.GetUtcNow().ToUnixTimeMilliseconds() * 1_000L);
            }
            else
            {
                _sequence++;
            }
            return _sequence;
        }
    }

    private void TrimHeldLocked()
    {
        while (_held.Count > MaxHeldEntries)
        {
            var dropped = _held[0];
            _held.RemoveAt(0);
            Interlocked.Add(ref _signalBytes, -dropped.ByteCount);
            var droppedEndPos = dropped.FirstPosition + dropped.Signals.Length - 1;
            if (droppedEndPos > _floorPosition) { _floorPosition = droppedEndPos; }
            if (_marks.TryGetValue(dropped.Publisher, out var mark))
            {
                var droppedEndSeq = dropped.FirstSignal + dropped.Signals.Length - 1;
                _marks[dropped.Publisher] = (Math.Max(mark.Floor, droppedEndSeq), mark.Last, mark.LastPosition);
            }
        }
    }

    public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct = default)
        => ReadPublisherSignalsAsync(publisher, since, limit, keepUnknown: false, ct);

    public Task<SignalPage> Read(long since, int limit, CancellationToken ct = default)
        => ReadBrainSignalsAsync(since, limit, keepUnknown: false, ct);

    internal Task<SignalPage> ReadBrainSignalsAsync(long since, int limit, bool keepUnknown, CancellationToken ct)
    {
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var list = new List<JournaledSignal>();
            foreach (var entry in _held)
            {
                if (!NeuronId.TryParse(entry.Publisher, out var pubId)) { continue; }
                for (var i = 0; i < entry.Signals.Length; i++)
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
            return Task.FromResult(new SignalPage(_floorPosition, _position, list));
        }
    }

    internal Task<SignalPage> ReadPublisherSignalsAsync(NeuronId publisher, long since, int limit, bool keepUnknown, CancellationToken ct)
    {
        SignalPage.CheckLimit(limit);
        if (publisher.Brain != Brain)
        {
            throw new UnauthorizedAccessException($"Neuron {publisher} is not in brain {Brain}.");
        }
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var pub = publisher.ToString();
            var mark = _marks.GetValueOrDefault(pub);
            var list = new List<JournaledSignal>();
            foreach (var entry in _held)
            {
                if (!string.Equals(entry.Publisher, pub, StringComparison.Ordinal)) { continue; }
                for (var i = 0; i < entry.Signals.Length; i++)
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
            return Task.FromResult(new SignalPage(mark.Floor, mark.Last, list));
        }
    }

    public Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(traceId);
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var list = new List<JournaledSignal>();
            foreach (var entry in _held)
            {
                if (!NeuronId.TryParse(entry.Publisher, out var pubId)) { continue; }
                for (var i = 0; i < entry.Signals.Length; i++)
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
            return Task.FromResult(new SignalPage(_floorPosition, _position, list));
        }
    }

    public IAsyncEnumerable<JournaledSignal> Watch(long since, CancellationToken ct = default)
        => SignalTail.Poll(
            (after, limit, token) => ReadBrainSignalsAsync(after, limit, keepUnknown: true, token),
            since,
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromSeconds(1),
            ct,
            () => { lock (_gate) { return _appended.Task; } },
            (wait, token) => Task.Delay(wait, _time, token));

    internal StoredSlice ReadStoredBrainSlice(long since, int limit)
    {
        lock (_gate)
        {
            var list = new List<StoredSignal>();
            foreach (var entry in _held)
            {
                for (var i = 0; i < entry.Signals.Length; i++)
                {
                    var pos = entry.FirstPosition + i;
                    if (pos <= since) { continue; }
                    list.Add(new StoredSignal(entry.Publisher, entry.FirstSignal + i, pos, entry.AtUnixMs, entry.Signals[i]));
                    if (list.Count >= limit) { break; }
                }
                if (list.Count >= limit) { break; }
            }
            return new StoredSlice(_floorPosition, _position, [.. list]);
        }
    }

    internal StoredSlice ReadStoredPublisherSlice(string publisher, long since, int limit)
    {
        lock (_gate)
        {
            var mark = _marks.GetValueOrDefault(publisher);
            var list = new List<StoredSignal>();
            foreach (var entry in _held)
            {
                if (!string.Equals(entry.Publisher, publisher, StringComparison.Ordinal)) { continue; }
                for (var i = 0; i < entry.Signals.Length; i++)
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
        => _recordCache.TryGetValue($"{ownerGrainId}|{stateName}", out var rec) && rec.Exists
            ? new JournalRecord(rec.Bytes, rec.Version, rec.StateType)
            : null;

    private Signal DecodeOrUnknown(JournaledSignalPayload payload)
        => _payloads.Types.TryResolve(payload.Type, out _)
            ? _payloads.DecodeSignal(payload)
            : new UnknownSignal(payload.Type) { Json = payload.Json };

    internal static string GrainOwnerKey(NeuronId id) => $"neuron.host/{id}";

    private static string StorageStateName(string name) => $"db.{name}";

    private static GrainId ParseOrCreateGrainId(string raw)
    {
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash < raw.Length - 1)
        {
            var prefix = raw[..slash];
            if (prefix is "neuron" or "neuron.host" or "neuron.host.reentrant" or "neuron.host.stateless" or "synapse.held")
            {
                return GrainId.Create(prefix, raw[(slash + 1)..]);
            }
        }
        return GrainId.Create("neuron.record", raw);
    }

    private sealed record HeldEntry(
        long Sequence,
        string Publisher,
        JournaledSignalPayload[] Signals,
        long FirstSignal,
        long FirstPosition,
        long AtUnixMs,
        long ByteCount);

    private sealed record CachedRecord(bool Exists, byte[] Bytes, long Version, string? StateType, string? ETag)
    {
        public StoredNeuronRecord ToStored() => new() { Bytes = Bytes, Version = Version, StateType = StateType };
    }
}

/// <summary>
/// Journaled signal whose alias is not compiled into the current <see cref="SignalTypeMap"/>.
/// </summary>
internal sealed record UnknownSignal(string Type) : Signal, IUntypedSignal
{
    public byte[]? Json { get; init; }
    public string Alias => Type;
    public System.Text.Json.JsonElement Payload => System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(Json ?? "null"u8.ToArray());
    public bool Equals(UnknownSignal? other) => other is not null && string.Equals(Type, other.Type, StringComparison.Ordinal);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Type);
}
