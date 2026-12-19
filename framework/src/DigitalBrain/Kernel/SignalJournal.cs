namespace DigitalBrain.Kernel;

internal sealed record SignalBatch<TSignal>(
    long BatchSequence,
    string Publisher,
    IReadOnlyList<TSignal> Signals,
    long FirstSignal,
    long FirstPosition,
    long AtUnixMs) : ISignalSpan
{
    int ISignalSpan.SignalCount => Signals.Count;
}

internal sealed class SignalJournal<TSignal>
{
    private readonly List<SignalBatch<TSignal>> _held = [];
    private readonly List<TrimmedRange> _trimmed = [];
    private readonly Dictionary<string, PublisherRange> _marks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _floors = new(StringComparer.Ordinal);

    public long BatchSequence { get; private set; }
    public long Position { get; private set; }

    public long FloorOf(string publisher) => _floors.GetValueOrDefault(publisher, 0);
    public long LastOf(string publisher) => _marks.GetValueOrDefault(publisher).Last;
    public long LastPositionOf(string publisher) => _marks.GetValueOrDefault(publisher).LastPosition;
    public IReadOnlyDictionary<string, PublisherRange> Marks => _marks;
    public IReadOnlyList<SignalBatch<TSignal>> HeldEntries => _held;
    public IReadOnlyList<TrimmedRange> TrimmedRanges => _trimmed;

    public SignalBatch<TSignal> Append(string publisher, IReadOnlyList<TSignal> signals, long atUnixMs)
    {
        ArgumentException.ThrowIfNullOrEmpty(publisher);
        ArgumentNullException.ThrowIfNull(signals);
        if (signals.Count == 0) { throw new ArgumentException("A signal batch requires at least one signal.", nameof(signals)); }
        var range = _marks.GetValueOrDefault(publisher);
        var nextBatchSeq = checked(BatchSequence + 1);
        var firstSignal = checked(range.Last + 1);
        var firstPos = checked(Position + 1);
        var batch = new SignalBatch<TSignal>(nextBatchSeq, publisher, signals, firstSignal, firstPos, atUnixMs);
        _held.Add(batch);
        var lastPos = firstPos + signals.Count - 1;
        _marks[publisher] = new PublisherRange(range.Floor, firstSignal + signals.Count - 1, lastPos);
        Position = lastPos;
        BatchSequence = nextBatchSeq;
        return batch;
    }

    public IEnumerable<SignalBatch<TSignal>> HeldAfter(long position, string? publisher, int limit)
    {
        var query = _held.Where(e => e.FirstPosition + e.Signals.Count - 1 > position);
        if (!string.IsNullOrEmpty(publisher)) { query = query.Where(e => string.Equals(e.Publisher, publisher, StringComparison.Ordinal)); }
        return query.Take(limit);
    }

    public void Trim(string publisher, long floorSequence, long floorPosition)
    {
        _floors[publisher] = Math.Max(_floors.GetValueOrDefault(publisher), floorPosition);
        _marks[publisher] = _marks.GetValueOrDefault(publisher) with { Floor = floorSequence };
        for (var index = _held.Count - 1; index >= 0; index--)
        {
            var entry = _held[index];
            if (!string.Equals(entry.Publisher, publisher, StringComparison.Ordinal) || entry.FirstSignal > floorSequence) { continue; }
            var drop = (int)Math.Min(entry.Signals.Count, floorSequence - entry.FirstSignal + 1);
            _trimmed.Add(new TrimmedRange(entry.Publisher, entry.FirstPosition, entry.FirstPosition + drop - 1, entry.FirstSignal, entry.FirstSignal + drop - 1));
            if (drop == entry.Signals.Count) { _held.RemoveAt(index); continue; }
            _held[index] = entry with { Signals = [.. entry.Signals.Skip(drop)], FirstSignal = entry.FirstSignal + drop, FirstPosition = entry.FirstPosition + drop };
        }
    }

    public long SequenceAt(string publisher, long position)
        => SignalSliceQuery.SequenceAt(_held, _trimmed, _marks, _floors, publisher, position);

    public long PositionAt(string publisher, long sequence)
        => SignalSliceQuery.PositionAt(_held, _trimmed, publisher, sequence);

    public Dictionary<string, PublisherRange> SnapshotMarks() => new(_marks, StringComparer.Ordinal);
    public Dictionary<string, long> SnapshotFloors() => new(_floors, StringComparer.Ordinal);

    public void Restore(
        long batchSequence,
        long position,
        IReadOnlyDictionary<string, PublisherRange> marks,
        IEnumerable<SignalBatch<TSignal>> held,
        IEnumerable<TrimmedRange>? trimmed = null,
        IReadOnlyDictionary<string, long>? floors = null)
    {
        var heldCopy = ReferenceEquals(held, _held) ? [.. _held] : held;
        var trimmedCopy = ReferenceEquals(trimmed, _trimmed) ? [.. _trimmed] : trimmed;
        BatchSequence = batchSequence;
        Position = position;
        _marks.Clear();
        foreach (var (pub, range) in marks) { _marks[pub] = range; }
        _held.Clear();
        _held.AddRange(heldCopy);
        _trimmed.Clear();
        if (trimmedCopy is not null) { _trimmed.AddRange(trimmedCopy); }
        SignalSliceQuery.RestoreFloors(_floors, _marks, _held, floors);
    }
}
