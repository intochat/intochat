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

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _mutationGate = new();
    private readonly Dictionary<NeuronId, NeuronDescriptor> _neuronsById = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapsesById = [];
    private MemoizedRoutingTable? _memoizedTable;

    public void RegisterNeuron(NeuronDescriptor neuron)
    {
        lock (_mutationGate)
        {
            _neuronsById[neuron.Id] = neuron;
            _memoizedTable = null;
        }
    }

    public bool UnregisterNeuron(NeuronId neuronId)
    {
        lock (_mutationGate)
        {
            if (!_neuronsById.Remove(neuronId)) { return false; }
            _memoizedTable = null;
            return true;
        }
    }

    public IReadOnlyList<NeuronDescriptor> GetNeurons()
        => GetOrBuildMemoizedTable().Neurons;

    public bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor)
        => GetOrBuildMemoizedTable().NeuronsById.TryGetValue(neuronId, out descriptor);

    public void Connect(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_mutationGate)
        {
            if (_synapsesById.ContainsKey(synapse.Id))
            {
                throw new InvalidOperationException(
                    $"Synapse '{synapse.Id}' is already connected. Use SetSynapseAsync to replace an active synapse atomically.");
            }

            _synapsesById.Add(synapse.Id, synapse);
            _memoizedTable = null;
        }
    }

    public void Set(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_mutationGate)
        {
            _synapsesById[synapse.Id] = synapse;
            _memoizedTable = null;
        }
    }

    public bool TryTransformSynapse(SynapseId synapseId, Func<ISynapse, ISynapse> transform)
    {
        ArgumentNullException.ThrowIfNull(transform);
        lock (_mutationGate)
        {
            if (!_synapsesById.TryGetValue(synapseId, out var current)) { return false; }
            var updated = transform(current);
            ArgumentNullException.ThrowIfNull(updated);
            if (updated.Id != synapseId)
            {
                throw new InvalidOperationException(
                    $"Synapse transform cannot change SynapseId from '{synapseId}' to '{updated.Id}'.");
            }

            if (ReferenceEquals(current, updated) || Equals(current, updated)) { return false; }
            _synapsesById[synapseId] = updated;
            _memoizedTable = null;
            return true;
        }
    }

    public bool Disconnect(SynapseId synapseId)
    {
        lock (_mutationGate)
        {
            if (!_synapsesById.Remove(synapseId)) { return false; }
            _memoizedTable = null;
            return true;
        }
    }

    public bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse)
        => GetOrBuildMemoizedTable().SynapsesById.TryGetValue(synapseId, out synapse);

    public IReadOnlyList<ISynapse> GetSynapses()
        => GetOrBuildMemoizedTable().Synapses;

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
    {
        var table = GetOrBuildMemoizedTable();
        if (publisherId is null) { return table.ExternalRoutes; }
        if (table.RoutesByNeuron.TryGetValue(publisherId.Value, out var routes)) { return routes; }
        return BuildRoutesForSource(publisherId.Value, meaning: null, table.Neurons, table.Synapses);
    }

    private MemoizedRoutingTable GetOrBuildMemoizedTable()
    {
        var current = Volatile.Read(ref _memoizedTable);
        if (current is not null) { return current; }

        lock (_mutationGate)
        {
            if (_memoizedTable is not null) { return _memoizedTable; }
            var neuronsCopy = new Dictionary<NeuronId, NeuronDescriptor>(_neuronsById);
            var synapsesCopy = new Dictionary<SynapseId, ISynapse>(_synapsesById);
            var rebuilt = BuildTable(neuronsCopy, synapsesCopy);
            Volatile.Write(ref _memoizedTable, rebuilt);
            return rebuilt;
        }
    }

    private static MemoizedRoutingTable BuildTable(
        Dictionary<NeuronId, NeuronDescriptor> neuronsById,
        Dictionary<SynapseId, ISynapse> synapsesById)
    {
        NeuronDescriptor[] neurons = [.. neuronsById.Values];
        ISynapse[] synapses = [.. synapsesById.Values];
        var byNeuron = new Dictionary<NeuronId, SynapseRoute[]>(neurons.Length);
        foreach (var source in neurons)
        {
            byNeuron[source.Id] = BuildRoutesForSource(source.Id, source.Meaning, neurons, synapses);
        }

        var external = new List<SynapseRoute>();
        foreach (var synapse in synapses)
        {
            if (!synapse.Source.MatchesExternalStimulus) { continue; }
            foreach (var target in neurons)
            {
                if (synapse.Target.IsSatisfiedBy(target.Id, target.Meaning))
                {
                    external.Add(new SynapseRoute(synapse, target));
                }
            }
        }

        return new MemoizedRoutingTable(neurons, neuronsById, synapses, synapsesById, byNeuron, [.. external]);
    }

    private static SynapseRoute[] BuildRoutesForSource(
        NeuronId sourceId,
        Vectors.EmbeddingVector? meaning,
        NeuronDescriptor[] targets,
        ISynapse[] synapses)
    {
        var routes = new List<SynapseRoute>();
        foreach (var synapse in synapses)
        {
            if (!synapse.Source.IsSatisfiedBy(sourceId, meaning)) { continue; }
            foreach (var target in targets)
            {
                if (target.Id != sourceId && synapse.Target.IsSatisfiedBy(target.Id, target.Meaning))
                {
                    routes.Add(new SynapseRoute(synapse, target));
                }
            }
        }

        return [.. routes];
    }

    private sealed record MemoizedRoutingTable(
        NeuronDescriptor[] Neurons,
        Dictionary<NeuronId, NeuronDescriptor> NeuronsById,
        ISynapse[] Synapses,
        Dictionary<SynapseId, ISynapse> SynapsesById,
        Dictionary<NeuronId, SynapseRoute[]> RoutesByNeuron,
        SynapseRoute[] ExternalRoutes);
}
