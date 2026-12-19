using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Synapses;

namespace DigitalBrain.Runtime.Orleans.Storage;

internal sealed partial class OrleansBrainJournal : IBrainJournal, IJournalView, IDisposable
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
    public SubscriptionIndex Subscriptions => _subscriptions;
    public long EstimatedSignalBytes => Interlocked.Read(ref _signalBytes);

    public Position Last
    {
        get { lock (_signalLock) { return new Position(_signals.Position); } }
    }

    public Position FloorOf(NeuronId? publisher)
    {
        lock (_signalLock)
        {
            return publisher is { } p ? new Position(_signals.FloorOf(p.ToString())) : new Position(BrainWideFloorLocked());
        }
    }

    public Position LastOf(NeuronId publisher)
    {
        lock (_signalLock) { return new Position(_signals.LastPositionOf(publisher.ToString())); }
    }

    public IEnumerable<AliasMark> Marks(NeuronId? publisher)
    {
        lock (_signalLock)
        {
            var pubFilter = publisher?.ToString();
            var map = new Dictionary<(string Publisher, string Alias), Position>();
            foreach (var entry in _signals.HeldEntries)
            {
                if (pubFilter is not null && !string.Equals(entry.Publisher, pubFilter, StringComparison.Ordinal)) { continue; }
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
        lock (_signalLock) { return _signals.SequenceAt(publisher.ToString(), position.Value); }
    }

    internal Position PositionAt(NeuronId publisher, long sequence)
    {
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
        var (floor, last, items) = ReadSignalSlice<PositionedSignal>(
            publisher?.ToString(),
            after.Value,
            limit,
            byPublisherSequence: false,
            (SignalBatch<JournaledSignalPayload> entry, int idx, long pos, long seq, out PositionedSignal item) =>
                TryMapPositioned(entry, idx, pos, publisher is null ? pos : seq, out item));
        return new JournalPage(new Position(floor), new Position(last), items);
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
        var (floor, last, items) = ReadSignalSlice<JournaledSignal>(
            publisherFilter: null,
            since,
            limit,
            byPublisherSequence: false,
            (SignalBatch<JournaledSignalPayload> entry, int idx, long pos, long _, out JournaledSignal item) =>
                TryMapJournaled(entry, idx, pos, keepUnknown, out item));
        return new SignalPage(floor, last, items);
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
        var (floor, last, items) = ReadSignalSlice<JournaledSignal>(
            publisher.ToString(),
            since,
            limit,
            byPublisherSequence: true,
            (SignalBatch<JournaledSignalPayload> entry, int idx, long _, long seq, out JournaledSignal item) =>
                TryMapJournaled(entry, idx, seq, keepUnknown, out item));
        return new SignalPage(floor, last, items);
    }

    public async Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(traceId);
        SignalPage.CheckLimit(limit);
        ct.ThrowIfCancellationRequested();
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        var (floor, last, items) = ReadSignalSlice<JournaledSignal>(
            publisherFilter: null,
            since,
            limit,
            byPublisherSequence: false,
            (SignalBatch<JournaledSignalPayload> entry, int idx, long pos, long _, out JournaledSignal item) =>
                TryMapTraceSignal(entry, idx, pos, traceId, out item));
        return new SignalPage(floor, last, items);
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

    internal async Task<StoredSlice> ReadStoredBrainSliceAsync(long since, int limit, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        var (floor, last, items) = ReadSignalSlice<StoredSignal>(
            publisherFilter: null,
            since,
            limit,
            byPublisherSequence: false,
            static (SignalBatch<JournaledSignalPayload> entry, int idx, long pos, long seq, out StoredSignal item) =>
            {
                item = new StoredSignal(entry.Publisher, seq, pos, entry.AtUnixMs, entry.Signals[idx]);
                return true;
            });
        return new StoredSlice(floor, last, [.. items]);
    }

    internal async Task<StoredSlice> ReadStoredPublisherSliceAsync(string publisher, long since, int limit, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        var (floor, last, items) = ReadSignalSlice<StoredSignal>(
            publisher,
            since,
            limit,
            byPublisherSequence: true,
            static (SignalBatch<JournaledSignalPayload> entry, int idx, long pos, long seq, out StoredSignal item) =>
            {
                item = new StoredSignal(entry.Publisher, seq, pos, entry.AtUnixMs, entry.Signals[idx]);
                return true;
            });
        return new StoredSlice(floor, last, [.. items]);
    }

    public void Dispose() => _outboxGate.Dispose();
}
