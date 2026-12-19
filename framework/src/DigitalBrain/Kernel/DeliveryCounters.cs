using DigitalBrain.Signals;

namespace DigitalBrain.Kernel;

internal interface ISignalConsumer
{
    bool TakesUntyped { get; }
    Task Consume(JournaledSignal signal, Func<IDisposable> enter, CancellationToken ct);
}

internal class DeliveryCounters(Action<NeuronId, NeuronId?, Position, Exception>? failed = null)
{
    private long _duplicates;
    private long _reads;
    private long _failures;
    private long _ephemeralOffersDropped;

    public long DuplicatesDropped => Interlocked.Read(ref _duplicates);
    public long HistoryReads => Interlocked.Read(ref _reads);
    public long ReactionFailures => Interlocked.Read(ref _failures);
    public long EphemeralOffersDropped => Interlocked.Read(ref _ephemeralOffersDropped);

    public void Duplicate() => Interlocked.Increment(ref _duplicates);
    public void Read() => Interlocked.Increment(ref _reads);
    public void EphemeralOfferDropped() => Interlocked.Increment(ref _ephemeralOffersDropped);

    public void Failure(NeuronId subscriber, NeuronId? source, Position position, Exception error)
    {
        Interlocked.Increment(ref _failures);
        failed?.Invoke(subscriber, source, position, error);
    }
}
