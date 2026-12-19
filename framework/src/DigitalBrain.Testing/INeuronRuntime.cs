using DigitalBrain.Access;

namespace DigitalBrain.Testing;

public interface INeuronRuntime : IAsyncDisposable
{
    NeuronRuntimeKind Kind { get; }

    BrainId Brain { get; }

    IServiceProvider Services { get; }

    EdgeAuthority Edge { get; }

    NeuronId Id(string type, string key) => new(Brain, type, key);

    T Get<T>(NeuronId id) where T : class;

    Task Idle();

    Task Elapse(TimeSpan by, CancellationToken ct);

    Task<IReadOnlyList<T>> Signals<T>(NeuronId publisher, CancellationToken ct) where T : Signal;

    async Task<IReadOnlyList<T>> WaitForSignals<T>(NeuronId publisher, int count, TimeSpan within, CancellationToken ct) where T : Signal
    {
        var deadline = DateTime.UtcNow + within;
        while (true)
        {
            await Idle().ConfigureAwait(false);
            var signals = await Signals<T>(publisher, ct).ConfigureAwait(false);
            if (signals.Count >= count) { return signals; }
            if (DateTime.UtcNow > deadline) { throw new TimeoutException($"{publisher} journaled {signals.Count} {typeof(T).Name}, not {count}, within {within}."); }
            await Elapse(TimeSpan.FromMilliseconds(50), ct).ConfigureAwait(false);
        }
    }

    Task ApproveAsPerson(string planId, CancellationToken ct);

    Task Restart(CancellationToken ct);

    Task Deactivate(NeuronId id);

    Task SeedState(NeuronId id, string json, CancellationToken ct);
}
