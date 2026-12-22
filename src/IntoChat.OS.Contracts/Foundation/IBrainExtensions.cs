using DigitalBrain.Invocation;

namespace DigitalBrain;

public interface IBrainContractBridge
{
    T Get<T>() where T : class;

    T Get<T>(string key) where T : class;

    T Get<T>(NeuronId id) where T : class;
}

public static class BrainExtensions
{
    extension(IBrain brain)
    {
        public T Get<T>() where T : class
            => RequireBridge(brain).Get<T>();

        public T Get<T>(string key) where T : class
            => RequireBridge(brain).Get<T>(key);

        public T Get<T>(NeuronId id) where T : class
            => RequireBridge(brain).Get<T>(id);

        public ValueTask<CauseId> Publish<TSignal>(TSignal signal, CancellationToken ct = default)
            where TSignal : Signal
            => brain.SendAsync(signal, ct);

        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(object? source, CancellationToken ct = default)
            where TSignal : Signal
        {
            return source switch
            {
                null => brain.On<TSignal>(ct),
                NeuronTarget target => brain.On<TSignal>(target, ct),
                INeuron neuron => brain.On<TSignal>(neuron, ct),
                NeuronId id => brain.On<TSignal>(id, ct),
                NeuronProxy proxy => brain.On<TSignal>(proxy.Target, ct),
                string text when NeuronId.TryParse(text, null, out var parsed) => brain.On<TSignal>(parsed, ct),
                _ => throw new ArgumentException($"Unsupported signal source '{source.GetType().Name}'.", nameof(source))
            };
        }
    }

    private static IBrainContractBridge RequireBridge(IBrain brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain as IBrainContractBridge
            ?? throw new NotSupportedException($"Brain '{brain.GetType().Name}' does not implement {nameof(IBrainContractBridge)}.");
    }
}
