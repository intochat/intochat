using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Topology;

public readonly record struct SynapseRoute(ISynapse Synapse, NeuronDescriptor Target);

public interface ISynapseGraph
{
    void RegisterNeuron(NeuronDescriptor neuron);

    bool UnregisterNeuron(NeuronId neuronId);

    IReadOnlyList<NeuronDescriptor> GetNeurons();

    bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor);

    ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask SetAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask<bool> TryTransformSynapseAsync(SynapseId synapseId, Func<ISynapse, ISynapse> transform, CancellationToken ct = default);

    ValueTask<bool> DisconnectAsync(SynapseId synapseId, CancellationToken ct = default);

    bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse);

    IReadOnlyList<ISynapse> GetSynapses();

    IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId);
}
