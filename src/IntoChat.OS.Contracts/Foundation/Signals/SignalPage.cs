namespace DigitalBrain.Kernel;

public sealed record JournaledSignal(NeuronId Publisher, long Sequence, Signal Signal, DateTimeOffset At, string? TraceId = null, string? CausationId = null);

public sealed record SignalPage(long Floor, long Last, IReadOnlyList<JournaledSignal> Signals)
{
    public const int MaxLimit = 1000;

    public static int CheckLimit(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxLimit);
        return limit;
    }
}
