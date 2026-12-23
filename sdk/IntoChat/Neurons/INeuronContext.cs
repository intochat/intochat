using IntoChat.Access;
using IntoChat.Kernel;

namespace IntoChat.Neurons;

public interface INeuronContext
{
    NeuronId Id { get; }

    Caller? Caller { get; }

    TimeProvider Time { get; }

    ITimers Timers { get; }

    IReminders Reminders { get; }

    IWires Wires { get; }

    IBrain? Brain => null;

    string? TraceId => null;

    Task Publish(Signal signal);

    Task PublishEphemeral(Signal signal) => Publish(signal);

    T Get<T>(NeuronId id) where T : class;

    ISignalHistory? SignalHistory => null;

    Task<StoredState?> ReadStoredStateAsync(NeuronId owner, string stateName, CancellationToken ct = default)
        => Task.FromResult<StoredState?>(null);

    Type? ClassOf(string neuronType) => null;

    void Defer(Func<Task> work);

    bool Interrupts(Exception error) => false;

    void Detach(Func<CancellationToken, Task> work) { _ = work(CancellationToken.None); }
}
