using System.Diagnostics;
using DigitalBrain.Access;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

internal sealed class TestOSBrain(TestOS os, BrainId brain) : IBrain
{
    public BrainId Id => brain;

    public T Get<T>() where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T)));

    public T Get<T>(string key) where T : class => Get<T>(BrainAddress.IdOf(brain, typeof(T), key));

    public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);

    public async ValueTask Publish<TSignal>(TSignal signal, CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        var publisher = TestCallerAmbient.Instance.Current?.Via is { } via && via.Brain == brain
            ? via
            : new NeuronId(brain, Brains.IBrain.Type, "main");
        if (signal.GetType().IsDefined(typeof(EphemeralSignalAttribute), inherit: false))
        {
            os.Listeners.Offered(publisher, [signal]);
            return;
        }

        var (traceId, causationId) = TestCause.Stamp();
        var journal = (IBrainJournal)os.Journal(brain);
        var start = Stopwatch.GetTimestamp();
        var commit = new Commit(publisher, State: null, [signal], Cursor: null, new Stamp(traceId, causationId));
        var result = await journal.Append(commit, ct).ConfigureAwait(false);
        RecordPublished(publisher, signal, traceId, start);
        await os.Delivery.NudgeFor(brain).Appended(publisher, result.Journaled(commit), result.FirstPosition, ct).ConfigureAwait(false);
    }

    public IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(string? from = null, CancellationToken ct = default)
        where TSignal : Signal
        => BrainSignalStream.On<TSignal>(os.Journal(brain), from, ct);

    public IAsyncEnumerable<BrainEvent<Signal>> On(Type[] signalTypes, string? from = null, CancellationToken ct = default)
        => BrainSignalStream.On(os.Journal(brain), signalTypes, from, ct);

    private void RecordPublished(NeuronId publisher, Signal signal, string traceId, long start)
    {
        if (os.ActivityTap is not { IsEnabled: true } tap) { return; }
        tap.Record(new BrainActivityEvent(
            BrainActivityKind.SignalPublished,
            brain,
            publisher,
            publisher,
            SignalAliases.Of(signal),
            Method: null,
            traceId,
            (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds,
            IsError: false,
            os.Clock.GetUtcNow()));
    }
}
