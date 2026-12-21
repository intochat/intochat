using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Topology;

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _mutationGate = new();
    private readonly Dictionary<NeuronId, NeuronDescriptor> _neuronsById = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapsesById = [];
    private TopologyIndex? _index;
    private int _indexRebuildCount;

    internal int IndexRebuildCount => Volatile.Read(ref _indexRebuildCount);

    public void RegisterNeuron(NeuronDescriptor neuron)
    {
        lock (_mutationGate)
        {
            _neuronsById[neuron.Id] = neuron;
            _index = null;
        }
    }

    public bool UnregisterNeuron(NeuronId neuronId)
    {
        lock (_mutationGate)
        {
            if (!_neuronsById.Remove(neuronId)) { return false; }
            _index = null;
            return true;
        }
    }

    public IReadOnlyList<NeuronDescriptor> GetNeurons() => GetOrBuildIndex().Neurons;

    public bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor)
        => GetOrBuildIndex().NeuronsById.TryGetValue(neuronId, out descriptor);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_mutationGate)
        {
            if (_synapsesById.ContainsKey(synapse.Id))
            {
                throw new InvalidOperationException(
                    $"Synapse '{synapse.Id}' is already connected. Use SetSynapseAsync to replace an active synapse atomically.");
            }

            _synapsesById.Add(synapse.Id, synapse);
            _index = null;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask SetAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_mutationGate)
        {
            _synapsesById[synapse.Id] = synapse;
            _index = null;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> TryTransformSynapseAsync(SynapseId synapseId, Func<ISynapse, ISynapse> transform, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(transform);
        lock (_mutationGate)
        {
            if (!_synapsesById.TryGetValue(synapseId, out var current)) { return ValueTask.FromResult(false); }
            var updated = transform(current);
            ArgumentNullException.ThrowIfNull(updated);
            if (updated.Id != synapseId)
            {
                throw new InvalidOperationException($"Synapse transform cannot change SynapseId from '{synapseId}' to '{updated.Id}'.");
            }

            if (ReferenceEquals(current, updated) || Equals(current, updated)) { return ValueTask.FromResult(false); }
            _synapsesById[synapseId] = updated;
            if (!Equals(current.Source, updated.Source) || !Equals(current.Target, updated.Target))
            {
                _index = null;
            }
            else if (_index is { } index && index.CellsById.TryGetValue(synapseId, out var cell))
            {
                cell.Synapse = updated;
            }

            return ValueTask.FromResult(true);
        }
    }

    public ValueTask<bool> DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_mutationGate)
        {
            if (!_synapsesById.Remove(synapseId)) { return ValueTask.FromResult(false); }
            _index = null;
            return ValueTask.FromResult(true);
        }
    }

    public bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse)
    {
        if (GetOrBuildIndex().CellsById.TryGetValue(synapseId, out var cell))
        {
            synapse = cell.Synapse;
            return true;
        }

        synapse = null;
        return false;
    }

    public IReadOnlyList<ISynapse> GetSynapses()
    {
        var cells = GetOrBuildIndex().Cells;
        var result = new ISynapse[cells.Length];
        for (var i = 0; i < cells.Length; i++) { result[i] = cells[i].Synapse; }
        return result;
    }

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
    {
        var index = GetOrBuildIndex();
        if (publisherId is null)
        {
            var ext = index.ExternalRoutes;
            var externalRoutes = new SynapseRoute[ext.Length];
            for (var i = 0; i < ext.Length; i++) { externalRoutes[i] = new SynapseRoute(ext[i].Cell.Synapse, ext[i].Target); }
            return externalRoutes;
        }

        var sourceId = publisherId.Value;
        var meaning = index.NeuronsById.TryGetValue(sourceId, out var desc) ? desc.Meaning : null;
        var routes = new List<SynapseRoute>();
        if (index.ByExactAddress.TryGetValue((sourceId.Type, sourceId.Key), out var exact))
        {
            TopologyIndex.AppendMatchingRoutes(exact, sourceId, meaning, routes);
        }

        if (index.ByNeuronType.TryGetValue(sourceId.Type, out var byType))
        {
            TopologyIndex.AppendMatchingRoutes(byType, sourceId, meaning, routes);
        }

        TopologyIndex.AppendMatchingRoutes(index.General, sourceId, meaning, routes);
        return routes;
    }

    private TopologyIndex GetOrBuildIndex()
    {
        var current = Volatile.Read(ref _index);
        if (current is not null) { return current; }
        lock (_mutationGate)
        {
            if (_index is not null) { return _index; }
            var rebuilt = TopologyIndex.Build(
                new Dictionary<NeuronId, NeuronDescriptor>(_neuronsById),
                new Dictionary<SynapseId, ISynapse>(_synapsesById));
            _indexRebuildCount++;
            Volatile.Write(ref _index, rebuilt);
            return rebuilt;
        }
    }
}
