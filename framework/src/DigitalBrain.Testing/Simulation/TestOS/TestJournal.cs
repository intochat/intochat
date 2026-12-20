using System.Runtime.ExceptionServices;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;

namespace DigitalBrain.Testing;

public sealed class TestJournal : IBrainJournal, ISignalHistory
{
    private readonly MemoryJournal _memoryJournal;
    private readonly TimeProvider _time;
    private int _saves;

    internal TestJournal(BrainId brain, TimeProvider time)
    {
        Brain = brain;
        _time = time;
        _memoryJournal = new MemoryJournal(brain, time);
    }

    public BrainId Brain { get; }

    public int Saves => _saves;

    internal MemoryJournal MemoryJournal => _memoryJournal;

    internal long Position => _memoryJournal.Last.Value;

    public long Last(NeuronId publisher) => _memoryJournal.LastSequenceOf(publisher);

    public long Floor(NeuronId publisher) => _memoryJournal.FloorOf(publisher).Value;

    public IReadOnlyList<JournaledSignal> Signals(NeuronId publisher)
    {
        var list = new List<JournaledSignal>();
        long since = 0;
        while (true)
        {
            var page = Completed(_memoryJournal.Read(publisher, since, 1000, CancellationToken.None));
            list.AddRange(page.Signals);
            if (page.Signals.Count < 1000 || page.Signals.Count == 0 || page.Signals[^1].Sequence >= page.Last) { break; }
            since = page.Signals[^1].Sequence;
        }
        return list;
    }

    public Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct)
        => _memoryJournal.Read(publisher, since, limit, ct);

    public Task<SignalPage> Read(long since, int limit, CancellationToken ct)
        => _memoryJournal.Read(since, limit, ct);

    public Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct)
        => _memoryJournal.ReadTrace(traceId, since, limit, ct);

    public IAsyncEnumerable<JournaledSignal> Watch(long since, CancellationToken ct)
        => _memoryJournal.Watch(since, ct);

    Task<CommitResult> IBrainJournal.Append(Commit commit, CancellationToken ct)
    {
        if (commit.State is { Change: StateChange.Write }) { Interlocked.Increment(ref _saves); }
        return _memoryJournal.Append(commit, ct);
    }

    Task<JournalRecord?> IBrainJournal.ReadRecord(NeuronId owner, string name, CancellationToken ct)
        => _memoryJournal.ReadRecord(owner, name, ct);

    internal Task<CommitResult> Append(Commit commit, CancellationToken ct = default)
        => ((IBrainJournal)this).Append(commit, ct);

    internal Task<JournalRecord?> ReadRecord(NeuronId owner, string name, CancellationToken ct = default)
        => _memoryJournal.ReadRecord(owner, name, ct);

    internal T? Load<T>(NeuronId id)
    {
        var record = Completed(_memoryJournal.ReadRecord(id, "state", CancellationToken.None));
        return record is null ? default : (T?)RuntimeProtocol.Deserialize(record.Bytes.Span, typeof(T));
    }

    internal IReadOnlyList<JournaledSignal> Save<T>(NeuronId id, T next, IReadOnlyList<Signal> signals)
    {
        var bytes = RuntimeProtocol.SerializeToUtf8Bytes(next, next?.GetType() ?? typeof(T));
        var stateWrite = new StateWrite("state", StateChange.Write, bytes, null);
        var stamp = TestCause.Stamp();
        var commit = new Commit(id, stateWrite, signals, null, new Stamp(stamp.TraceId, stamp.CausationId));
        return Completed(Append(commit, CancellationToken.None)).Journaled(commit);
    }

    internal IReadOnlyList<JournaledSignal> Append(NeuronId publisher, IReadOnlyList<Signal> signals)
    {
        var stamp = TestCause.Stamp();
        var commit = new Commit(publisher, null, signals, null, new Stamp(stamp.TraceId, stamp.CausationId));
        return Completed(Append(commit, CancellationToken.None)).Journaled(commit);
    }

    internal void Seed(NeuronId id, JsonElement state)
    {
        var bytes = RuntimeProtocol.SerializeToUtf8Bytes(state, typeof(JsonElement));
        var commit = new Commit(id, new StateWrite("state", StateChange.Write, bytes, null), [], null, new Stamp(null, null));
        _ = Completed(_memoryJournal.Append(commit, CancellationToken.None));
    }

    internal void Clear(NeuronId id)
    {
        var commit = new Commit(id, new StateWrite("state", StateChange.Clear, ReadOnlyMemory<byte>.Empty, null), [], null, new Stamp(null, null));
        _ = Completed(_memoryJournal.Append(commit, CancellationToken.None));
    }

    internal IEnumerable<NeuronId> Publishers() => _memoryJournal.Marks(null).Select(m => m.Publisher).Distinct();

    internal void Checkpoint(NeuronId publisher, TestOSOptions options, long? lowestLive)
    {
        var cutoff = _time.GetUtcNow() - options.HistoryWindowAge;
        var signals = Signals(publisher);
        var floor = RetentionMath.Floor(Last(publisher), options.HistoryWindowSignals, signals.Count(entry => entry.At > cutoff), lowestLive);
        var floorPos = _memoryJournal.PositionAt(publisher, floor).Value;
        _memoryJournal.Trim(publisher, floor, floorPos);
    }

    private static T Completed<T>(Task<T> task)
    {
        if (task.IsCompletedSuccessfully) { return task.Result; }
        if (task.IsFaulted && task.Exception?.InnerException is { } error) { ExceptionDispatchInfo.Capture(error).Throw(); }
        throw new InvalidOperationException("Expected synchronous completion from MemoryJournal.");
    }
}
