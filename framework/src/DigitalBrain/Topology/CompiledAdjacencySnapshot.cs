using DigitalBrain.Synapses;

namespace DigitalBrain.Topology;

public readonly record struct CompiledAdjacencyEdge(
    int TargetNeuronIndex,
    ISynapse Synapse,
    float ExcitatoryRowNormalizationScale);

public sealed class CompiledAdjacencySnapshot
{
    private readonly NeuronDescriptor[] _neurons;
    private readonly Dictionary<NeuronId, int> _neuronIndices;
    private readonly ISynapse[] _allSynapses;
    private readonly int[] _rowOffsets;
    private readonly CompiledAdjacencyEdge[] _outgoingEdges;
    private readonly CompiledAdjacencyEdge[] _externalStimulusEdges;
    private readonly ActivationThreshold _defaultThreshold;
    private readonly float _maxExcitatoryRowBudget;

    internal CompiledAdjacencySnapshot(
        long neuronVersion,
        long synapseVersion,
        NeuronDescriptor[] neurons,
        Dictionary<NeuronId, int> neuronIndices,
        ISynapse[] allSynapses,
        int[] rowOffsets,
        CompiledAdjacencyEdge[] outgoingEdges,
        CompiledAdjacencyEdge[] externalStimulusEdges,
        ActivationThreshold defaultThreshold,
        float maxExcitatoryRowBudget)
    {
        NeuronVersion = neuronVersion;
        SynapseVersion = synapseVersion;
        _neurons = neurons;
        _neuronIndices = neuronIndices;
        _allSynapses = allSynapses;
        _rowOffsets = rowOffsets;
        _outgoingEdges = outgoingEdges;
        _externalStimulusEdges = externalStimulusEdges;
        _defaultThreshold = defaultThreshold;
        _maxExcitatoryRowBudget = maxExcitatoryRowBudget;
    }

    public long NeuronVersion { get; }

    public long SynapseVersion { get; }

    public IReadOnlyList<NeuronDescriptor> Neurons => _neurons;

    public ReadOnlyMemory<CompiledAdjacencyEdge> GetOutgoingEdges(NeuronId? publisherId)
    {
        if (publisherId is null)
        {
            return _externalStimulusEdges;
        }

        if (_neuronIndices.TryGetValue(publisherId.Value, out var srcIndex))
        {
            var start = _rowOffsets[srcIndex];
            return _outgoingEdges.AsMemory(start, _rowOffsets[srcIndex + 1] - start);
        }

        return CompileAdHocEdgesForUnmountedPublisher(publisherId.Value);
    }

    public IReadOnlyList<ISynapse> FindVetoSynapsesMatching(NeuronId? publisherId, NeuronDescriptor subscriber)
    {
        var publisherDesc = publisherId is { } id
            ? (_neuronIndices.TryGetValue(id, out var idx) ? _neurons[idx] : NeuronDescriptor.Unmounted(id, _defaultThreshold))
            : (NeuronDescriptor?)null;

        var matches = new List<ISynapse>();
        foreach (var synapse in _allSynapses)
        {
            if (synapse is not VetoSynapse) { continue; }
            var sourceMatches = publisherDesc is { } pub
                ? synapse.Source.IsSatisfiedBy(pub)
                : synapse.Source.MatchesExternalStimulus;
            if (sourceMatches && synapse.Target.IsSatisfiedBy(subscriber))
            {
                matches.Add(synapse);
            }
        }

        return matches;
    }

    private ReadOnlyMemory<CompiledAdjacencyEdge> CompileAdHocEdgesForUnmountedPublisher(NeuronId unmountedPublisher)
    {
        var descriptor = NeuronDescriptor.Unmounted(unmountedPublisher, _defaultThreshold);
        var matching = _allSynapses.Where(s => s.Source.IsSatisfiedBy(descriptor)).ToList();
        var edges = new List<CompiledAdjacencyEdge>();
        InMemorySynapseGraph.CompileRow(sourceIndex: -1, _neurons, matching, _maxExcitatoryRowBudget, edges);
        return edges.ToArray();
    }
}
