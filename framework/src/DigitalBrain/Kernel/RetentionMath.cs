namespace DigitalBrain.Kernel;

internal static class RetentionMath
{
    public static long Floor(long last, int windowSignals, long newerThanAge, long? lowestLive)
    {
        var window = Math.Max(windowSignals, newerThanAge);
        return Math.Max(0, Math.Min(lowestLive ?? long.MaxValue, last - window));
    }

    public static long? LowestCursor(IEnumerable<long> subscriberCursors)
    {
        ArgumentNullException.ThrowIfNull(subscriberCursors);
        long? lowest = null;
        foreach (var cursor in subscriberCursors)
        {
            if (lowest is null || cursor < lowest.Value)
            {
                lowest = cursor;
            }
        }

        return lowest;
    }

    public static long ComputeFloor(long last, int windowSignals, long newerThanAge, IEnumerable<long> subscriberCursors)
    {
        var lowest = LowestCursor(subscriberCursors);
        return Floor(last, windowSignals, newerThanAge, lowest);
    }

    public static bool ShouldCompact(long newFloor, long currentFloor) => newFloor > currentFloor;

    public static bool IsRetained(long entrySequence, long retentionFloor) => entrySequence > retentionFloor;

    public static (long FromSequence, long ToSequence)? CompactionRange(long currentFloor, long newFloor)
    {
        if (newFloor <= currentFloor) { return null; }
        return (currentFloor + 1, newFloor);
    }
}
