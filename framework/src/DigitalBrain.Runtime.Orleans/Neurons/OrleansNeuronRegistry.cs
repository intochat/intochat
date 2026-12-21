using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Runtime.Orleans.Neurons;

public sealed class OrleansNeuronRegistry
{
    private readonly ConcurrentDictionary<NeuronId, INeuron> _neurons = new();

    public void Register(INeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        _neurons[neuron.Id] = neuron;
    }

    public bool TryGet(NeuronId id, [NotNullWhen(true)] out INeuron? neuron)
        => _neurons.TryGetValue(id, out neuron);

    public bool Unregister(NeuronId id)
        => _neurons.TryRemove(id, out _);

    public IReadOnlyList<NeuronId> GetRegisteredIds()
        => [.. _neurons.Keys];
}
