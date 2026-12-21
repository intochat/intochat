using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Runtime.Orleans.Neurons;

public sealed record NeuronFactoryRegistration(
    string NeuronType,
    Func<IServiceProvider, NeuronId, INeuron> Factory);

public sealed class OrleansNeuronRegistry
{
    private readonly ConcurrentDictionary<NeuronId, INeuron> _instances = new();
    private readonly Dictionary<string, Func<IServiceProvider, NeuronId, INeuron>> _factories = new(StringComparer.Ordinal);

    public OrleansNeuronRegistry(IEnumerable<NeuronFactoryRegistration>? factories = null)
    {
        if (factories is null) { return; }
        foreach (var registration in factories)
        {
            _factories[registration.NeuronType] = registration.Factory;
        }
    }

    public void Register(INeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _instances[neuron.Id] = neuron;
    }

    public bool TryGet(NeuronId id, [NotNullWhen(true)] out INeuron? neuron)
        => _instances.TryGetValue(id, out neuron);

    public bool CanResolve(NeuronId id)
        => _instances.ContainsKey(id) || _factories.ContainsKey(id.Type);

    public bool TryResolve(NeuronId id, IServiceProvider services, [NotNullWhen(true)] out INeuron? neuron)
    {
        if (_instances.TryGetValue(id, out neuron)) { return true; }
        if (_factories.TryGetValue(id.Type, out var factory))
        {
            neuron = factory(services, id);
            return true;
        }

        neuron = null;
        return false;
    }

    public bool Unregister(NeuronId id) => _instances.TryRemove(id, out _);

    public IReadOnlyList<NeuronId> GetRegisteredIds() => [.. _instances.Keys];
}
