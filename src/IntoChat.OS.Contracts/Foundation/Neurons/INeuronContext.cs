using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Kernel;

namespace DigitalBrain.Neurons;

public interface INeuronContext
{
    NeuronId Id { get; }

    Caller? Caller { get; }

    TimeProvider Time { get; }

    ITimers Timers { get; }

    IReminders Reminders { get; }

    IWires Wires { get; }

    string? TraceId => null;

    Task Publish(Signal signal);

    Task PublishEphemeral(Signal signal) => Publish(signal);

    T Get<T>(NeuronId id) where T : class;

    ISignalHistory? SignalHistory => null;

    Task<StoredState?> ReadStoredStateAsync(NeuronId owner, string stateName, CancellationToken ct = default)
        => Task.FromResult<StoredState?>(null);

    IOffers Offers => Get<IOffers>(new NeuronId(Id.Brain, "component.offers", IOffers.DefaultKey));

    T Get<T>(BindingTarget target) where T : class => target switch
    {
        BindingTarget.Local local => Get<T>(local.Neuron),
        _ => throw new NotSupportedException($"Binding target {target.GetType().Name} is not supported by this context."),
    };

    Type? ClassOf(string neuronType) => null;

    void Defer(Func<Task> work);

    bool Interrupts(Exception error) => false;

    void Detach(Func<CancellationToken, Task> work) { _ = work(CancellationToken.None); }
}
