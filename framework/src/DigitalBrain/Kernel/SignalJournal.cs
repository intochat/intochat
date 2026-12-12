namespace DigitalBrain.Kernel;

/// <summary>One committed batch of signals inside a brain's signal stream.</summary>
internal sealed record SignalBatch<TSignal>(
    long BatchSequence,
    string Publisher,
    IReadOnlyList<TSignal> Signals,
    long FirstSignal,
    long FirstPosition,
    long AtUnixMs);

/// <summary>
/// Pure DDD aggregate for one brain's ordered signal log: monotonic brain-wide <see cref="Position"/>,
/// per-publisher sequence ranges, and retention trimming. Holds zero per-neuron state records.
/// </summary>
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

    /// <summary>Atomically numbers and appends a non-empty batch of signals for <paramref name="publisher"/>.</summary>
    public SignalBatch<TSignal> Append(string publisher, IReadOnlyList<TSignal> signals, long atUnixMs)
    {
        ArgumentException.ThrowIfNullOrEmpty(publisher);
        ArgumentNullException.ThrowIfNull(signals);
        if (signals.Count == 0)
        {
            throw new ArgumentException("A signal batch requires at least one signal.", nameof(signals));
        }

        var range = _marks.GetValueOrDefault(publisher);
        var nextBatchSeq = checked(BatchSequence + 1);
        var firstSignal = checked(range.Last + 1);
        var firstPos = checked(Position + 1);

        var batch = new SignalBatch<TSignal>(nextBatchSeq, publisher, signals, firstSignal, firstPos, atUnixMs);
        _held.Add(batch);

        var lastSignal = firstSignal + signals.Count - 1;
        var lastPos = firstPos + signals.Count - 1;
        _marks[publisher] = new PublisherRange(range.Floor, lastSignal, lastPos);
        Position = lastPos;
        BatchSequence = nextBatchSeq;
        return batch;
    }

    public IEnumerable<SignalBatch<TSignal>> HeldAfter(long position, string? publisher, int limit)
    {
        var query = _held.Where(e => e.FirstPosition + e.Signals.Count - 1 > position);
        if (!string.IsNullOrEmpty(publisher))
        {
            query = query.Where(e => string.Equals(e.Publisher, publisher, StringComparison.Ordinal));
        }
        return query.Take(limit);
    }

    public void Trim(string publisher, long floorSequence, long floorPosition)
    {
        _floors[publisher] = Math.Max(_floors.GetValueOrDefault(publisher), floorPosition);
        _marks[publisher] = _marks.GetValueOrDefault(publisher) with { Floor = floorSequence };
        for (var index = _held.Count - 1; index >= 0; index--)
        {
            var entry = _held[index];
            if (!string.Equals(entry.Publisher, publisher, StringComparison.Ordinal) || entry.FirstSignal > floorSequence)
            {
                continue;
            }
            var drop = (int)Math.Min(entry.Signals.Count, floorSequence - entry.FirstSignal + 1);
            _trimmed.Add(new TrimmedRange(entry.Publisher, entry.FirstPosition, entry.FirstPosition + drop - 1, entry.FirstSignal, entry.FirstSignal + drop - 1));
            if (drop == entry.Signals.Count)
            {
                _held.RemoveAt(index);
                continue;
            }
            _held[index] = entry with
            {
                Signals = [.. entry.Signals.Skip(drop)],
                FirstSignal = entry.FirstSignal + drop,
                FirstPosition = entry.FirstPosition + drop,
            };
        }
    }

    public long SequenceAt(string publisher, long position)
    {
        if (position <= 0) { return 0; }
        foreach (var entry in _held)
        {
            if (entry.Publisher == publisher
                && position >= entry.FirstPosition
                && position < entry.FirstPosition + entry.Signals.Count)
            {
                return entry.FirstSignal + (position - entry.FirstPosition);
            }
        }
        foreach (var trimmed in _trimmed)
        {
            if (trimmed.Publisher == publisher
                && position >= trimmed.FirstPosition
                && position <= trimmed.LastPosition)
            {
                return trimmed.FirstSignal + (position - trimmed.FirstPosition);
            }
        }

        long lastSeq = 0;
        long lastPos = 0;
        foreach (var entry in _held)
        {
            if (entry.Publisher == publisher && entry.FirstPosition <= position && entry.FirstPosition > lastPos)
            {
                lastPos = entry.FirstPosition;
                lastSeq = entry.FirstSignal + entry.Signals.Count - 1;
            }
        }
        foreach (var trimmed in _trimmed)
        {
            if (trimmed.Publisher == publisher && trimmed.FirstPosition <= position && trimmed.FirstPosition > lastPos)
            {
                lastPos = trimmed.FirstPosition;
                lastSeq = trimmed.LastSignal;
            }
        }
        if (lastSeq > 0) { return lastSeq; }

        if (_marks.TryGetValue(publisher, out var mark) && mark.Floor > 0 && position <= _floors.GetValueOrDefault(publisher))
        {
            return mark.Floor;
        }
        return 0;
    }

    public long PositionAt(string publisher, long sequence)
    {
        if (sequence <= 0) { return 0; }
        foreach (var entry in _held)
        {
            if (entry.Publisher == publisher
                && sequence >= entry.FirstSignal
                && sequence < entry.FirstSignal + entry.Signals.Count)
            {
                return entry.FirstPosition + (sequence - entry.FirstSignal);
            }
        }
        foreach (var trimmed in _trimmed)
        {
            if (trimmed.Publisher == publisher
                && sequence >= trimmed.FirstSignal
                && sequence <= trimmed.LastSignal)
            {
                return trimmed.FirstPosition + (sequence - trimmed.FirstSignal);
            }
        }
        return 0;
    }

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
        foreach (var (pub, range) in marks)
        {
            _marks[pub] = range;
        }
        _held.Clear();
        _held.AddRange(heldCopy);
        _trimmed.Clear();
        if (trimmedCopy is not null)
        {
            _trimmed.AddRange(trimmedCopy);
        }
        _floors.Clear();
        if (floors is not null)
        {
            foreach (var (pub, floorPos) in floors)
            {
                if (floorPos > 0)
                {
                    _floors[pub] = floorPos;
                }
            }
        }
        foreach (var (pub, range) in _marks)
        {
            if (range.Floor <= 0 || _floors.ContainsKey(pub))
            {
                continue;
            }

            long? firstHeldPosition = null;
            foreach (var entry in _held)
            {
                if (string.Equals(entry.Publisher, pub, StringComparison.Ordinal))
                {
                    firstHeldPosition = entry.FirstPosition;
                    break;
                }
            }

            var floorPos = firstHeldPosition is { } first ? first - 1 : range.LastPosition;
            if (floorPos > 0)
            {
                _floors[pub] = floorPos;
            }
        }
    }
}
