using IntoChat.Invocation;

namespace IntoChat;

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
            => brain is IBrainContractBridge bridge ? bridge.Get<T>() : brain.Get<T>("");

        public T Get<T>(string key) where T : class
            => brain is IBrainContractBridge bridge ? bridge.Get<T>(key) : NeuronProxies.Create<T>(brain, new NeuronId(brain.Id, typeof(T).Name, key));

        public T Get<T>(NeuronId id) where T : class
            => brain is IBrainContractBridge bridge ? bridge.Get<T>(id) : NeuronProxies.Create<T>(brain, id);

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
                _ => throw new ArgumentException($"Unsupported signal source '{source.GetType().Name}'.", nameof(source)),
            };
        }
    }

    public static bool MatchesPublisher(NeuronId publisher, string? from)
        => string.IsNullOrWhiteSpace(from)
            || string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
            || string.Equals(publisher.Key, from, StringComparison.Ordinal)
            || string.Equals(publisher.Type, from, StringComparison.Ordinal)
            || (NeuronId.TryParse(from, out var id) && publisher == id);

    public static string BrainOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (NeuronId.TryParse(key, out var neuron)) { return neuron.Brain.Value; }
        var sep = key.IndexOf('/', StringComparison.Ordinal);
        return sep < 0 ? key : key[..sep];
    }

    public static bool BelongsTo(string key, string brain)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrEmpty(brain);
        return key.Length == brain.Length
            ? string.Equals(key, brain, StringComparison.Ordinal)
            : key.Length > brain.Length && key[brain.Length] == '/' && key.StartsWith(brain, StringComparison.Ordinal);
    }

    private static IBrainContractBridge RequireBridge(IBrain brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain as IBrainContractBridge
            ?? throw new NotSupportedException($"Brain '{brain.GetType().Name}' does not implement {nameof(IBrainContractBridge)}.");
    }
}
