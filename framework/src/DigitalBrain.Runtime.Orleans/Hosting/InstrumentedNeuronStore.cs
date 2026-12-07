using System.Diagnostics;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal interface INeuronStore
{
    Task<TState?> Load<TState>() where TState : class;
    Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class;
    Task Publish(Signal signal);
    Task PublishEphemeral(Signal signal);
    Task Clear();
}

internal sealed class KernelNeuronStore(KernelState state) : INeuronStore
{
    public Task<TState?> Load<TState>() where TState : class => state.Load<TState>();
    public Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class => state.Save(next, signals);
    public Task Publish(Signal signal) => state.Publish(signal);
    public Task PublishEphemeral(Signal signal) => state.PublishEphemeral(signal);
    public Task Clear() => state.Clear();
}

internal sealed class InstrumentedNeuronStore(
    INeuronStore inner,
    NeuronId id,
    IBrainActivityTap tap,
    TimeProvider time,
    Func<string?> traceId) : INeuronStore
{
    public async Task<TState?> Load<TState>() where TState : class
    {
        if (!tap.IsEnabled) { return await inner.Load<TState>().ConfigureAwait(true); }
        var start = Stopwatch.GetTimestamp();
        var loaded = await inner.Load<TState>().ConfigureAwait(true);
        Record(BrainActivityKind.MemoryRead, typeof(TState).Name, "Load", start);
        return loaded;
    }

    public async Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class
    {
        if (!tap.IsEnabled) { await inner.Save(next, signals).ConfigureAwait(true); return; }
        var start = Stopwatch.GetTimestamp();
        await inner.Save(next, signals).ConfigureAwait(true);
        var now = time.GetUtcNow();
        var trace = traceId();
        Emit(BrainActivityKind.MemoryWrite, typeof(TState).Name, "Save", trace, (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds, now);
        for (var i = 0; i < signals.Count; i++)
        {
            Emit(BrainActivityKind.SignalPublished, SignalAliases.Of(signals[i]), null, trace, 0, now);
        }
    }

    public async Task Publish(Signal signal)
    {
        if (!tap.IsEnabled) { await inner.Publish(signal).ConfigureAwait(true); return; }
        var start = Stopwatch.GetTimestamp();
        await inner.Publish(signal).ConfigureAwait(true);
        Record(BrainActivityKind.SignalPublished, SignalAliases.Of(signal), method: null, start);
    }

    public Task PublishEphemeral(Signal signal) => inner.PublishEphemeral(signal);
    public Task Clear() => inner.Clear();

    private void Record(BrainActivityKind kind, string subject, string? method, long start) =>
        Emit(kind, subject, method, traceId(), (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds, time.GetUtcNow());

    private void Emit(BrainActivityKind kind, string subject, string? method, string? trace, long durationUs, DateTimeOffset now) =>
        tap.Record(new BrainActivityEvent(kind, id.Brain, id, id, subject, method, trace, durationUs, IsError: false, now));
}
