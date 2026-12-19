namespace DigitalBrain.Runtime.Orleans.Signalling;

internal sealed class RuntimeClock(TimeProvider time)
{
    private long _offsetTicks;

    public DateTimeOffset Now => time.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _offsetTicks));

    internal void Advance(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
}
