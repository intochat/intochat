namespace DigitalBrain.Kernel;

internal static class SignalSliceQuery
{
    public static long SequenceAt<TSpan>(
        IReadOnlyList<TSpan> held,
        IReadOnlyList<TrimmedRange> trimmed,
        IReadOnlyDictionary<string, PublisherRange> marks,
        IReadOnlyDictionary<string, long> floors,
        string publisher,
        long position) where TSpan : ISignalSpan
    {
        if (position <= 0) { return 0; }
        if (TryExactSequence(held, trimmed, publisher, position, out var exact)) { return exact; }
        var prior = FindHighestPriorSequence(held, trimmed, publisher, position);
        if (prior > 0) { return prior; }
        return marks.TryGetValue(publisher, out var mark) && mark.Floor > 0 && position <= floors.GetValueOrDefault(publisher)
            ? mark.Floor : 0;
    }

    private static bool TryExactSequence<TSpan>(
        IReadOnlyList<TSpan> held, IReadOnlyList<TrimmedRange> trimmed, string publisher, long position, out long sequence) where TSpan : ISignalSpan
    {
        foreach (var entry in held)
        {
            if (entry.Publisher == publisher && position >= entry.FirstPosition && position < entry.FirstPosition + entry.SignalCount)
            {
                sequence = entry.FirstSignal + (position - entry.FirstPosition);
                return true;
            }
        }
        foreach (var item in trimmed)
        {
            if (item.Publisher == publisher && position >= item.FirstPosition && position <= item.LastPosition)
            {
                sequence = item.FirstSignal + (position - item.FirstPosition);
                return true;
            }
        }
        sequence = 0;
        return false;
    }

    private static long FindHighestPriorSequence<TSpan>(
        IReadOnlyList<TSpan> held, IReadOnlyList<TrimmedRange> trimmed, string publisher, long position) where TSpan : ISignalSpan
    {
        long lastSeq = 0;
        long lastPos = 0;
        foreach (var entry in held)
        {
            if (entry.Publisher == publisher && entry.FirstPosition <= position && entry.FirstPosition > lastPos)
            {
                lastPos = entry.FirstPosition;
                lastSeq = entry.FirstSignal + entry.SignalCount - 1;
            }
        }
        foreach (var item in trimmed)
        {
            if (item.Publisher == publisher && item.FirstPosition <= position && item.FirstPosition > lastPos)
            {
                lastPos = item.FirstPosition;
                lastSeq = item.LastSignal;
            }
        }
        return lastSeq;
    }

    public static long PositionAt<TSpan>(
        IReadOnlyList<TSpan> held, IReadOnlyList<TrimmedRange> trimmed, string publisher, long sequence) where TSpan : ISignalSpan
    {
        if (sequence <= 0) { return 0; }
        foreach (var entry in held)
        {
            if (entry.Publisher == publisher && sequence >= entry.FirstSignal && sequence < entry.FirstSignal + entry.SignalCount)
            {
                return entry.FirstPosition + (sequence - entry.FirstSignal);
            }
        }
        foreach (var item in trimmed)
        {
            if (item.Publisher == publisher && sequence >= item.FirstSignal && sequence <= item.LastSignal)
            {
                return item.FirstPosition + (sequence - item.FirstSignal);
            }
        }
        return 0;
    }

    public static void RestoreFloors<TSpan>(
        Dictionary<string, long> targetFloors,
        Dictionary<string, PublisherRange> marks,
        IReadOnlyList<TSpan> held,
        IReadOnlyDictionary<string, long>? restoredFloors) where TSpan : ISignalSpan
    {
        targetFloors.Clear();
        if (restoredFloors is not null)
        {
            foreach (var (pub, floorPos) in restoredFloors) { if (floorPos > 0) { targetFloors[pub] = floorPos; } }
        }
        foreach (var (pub, range) in marks)
        {
            if (range.Floor <= 0 || targetFloors.ContainsKey(pub)) { continue; }
            long? firstHeldPosition = null;
            foreach (var entry in held)
            {
                if (string.Equals(entry.Publisher, pub, StringComparison.Ordinal)) { firstHeldPosition = entry.FirstPosition; break; }
            }
            var floorPos = firstHeldPosition is { } first ? first - 1 : range.LastPosition;
            if (floorPos > 0) { targetFloors[pub] = floorPos; }
        }
    }
}
