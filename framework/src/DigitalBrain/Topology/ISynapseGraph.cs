using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Topology;

public readonly record struct SynapseRoute(ISynapse Synapse, NeuronDescriptor Target);

public interface ISynapseGraph
{
    void RegisterNeuron(NeuronDescriptor neuron);

    bool UnregisterNeuron(NeuronId neuronId);

    IReadOnlyList<NeuronDescriptor> GetNeurons();

    bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor);

    void Connect(ISynapse synapse);

    void Set(ISynapse synapse);

    bool TryTransformSynapse(SynapseId synapseId, Func<ISynapse, ISynapse> transform);

    bool Disconnect(SynapseId synapseId);

    bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse);

    IReadOnlyList<ISynapse> GetSynapses();

    IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId);
}
