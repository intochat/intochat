using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Specifications;

namespace DigitalBrain.Topology;

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _mutationGate = new();
    private readonly Dictionary<NeuronId, NeuronDescriptor> _neuronsById = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapsesById = [];
    private readonly Dictionary<SynapseId, SynapseWeightSlot> _weightSlots = [];
    private TopologyIndex? _index;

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
            UpsertWeightSlot(synapse);
            _index = null;
        }
    }

    public void Set(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_mutationGate)
        {
            _synapsesById[synapse.Id] = synapse;
            UpsertWeightSlot(synapse);
            _index = null;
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
                throw new InvalidOperationException($"Synapse transform cannot change SynapseId from '{synapseId}' to '{updated.Id}'.");
            }

            if (ReferenceEquals(current, updated) || Equals(current, updated)) { return false; }
            _synapsesById[synapseId] = updated;
            UpsertWeightSlot(updated);
            _index = null;
            return true;
        }
    }

    public bool ReinforceSynapse(SynapseId synapseId, float deltaStep, float rowExcitatoryBudget = 0f)
    {
        lock (_mutationGate)
        {
            if (!_weightSlots.TryGetValue(synapseId, out var slot)) { return false; }
            if (!slot.TryAddDelta(deltaStep)) { return false; }
            if (rowExcitatoryBudget > 0f && _synapsesById.TryGetValue(synapseId, out var synapse))
            {
                EnforceExcitatoryBudgetLocked(synapse.Source, rowExcitatoryBudget);
            }

            return true;
        }
    }

    public float GetEffectiveWeight(SynapseId synapseId, float fallbackWeight = 0f)
    {
        lock (_mutationGate)
        {
            return _weightSlots.TryGetValue(synapseId, out var slot) ? slot.EffectiveWeight : fallbackWeight;
        }
    }

    public IReadOnlyDictionary<SynapseId, float> GetLearnedDeltas(PackId? packId = null)
    {
        lock (_mutationGate)
        {
            var result = new Dictionary<SynapseId, float>();
            foreach (var (id, slot) in _weightSlots)
            {
                if (MathF.Abs(slot.LearnedDelta) <= 1e-5f) { continue; }
                if (packId is not null && (!_synapsesById.TryGetValue(id, out var s) || s.PackId != packId)) { continue; }
                result[id] = slot.LearnedDelta;
            }

            return result;
        }
    }

    public int DisconnectPack(PackId packId)
    {
        lock (_mutationGate)
        {
            var toRemove = new List<SynapseId>();
            foreach (var (id, synapse) in _synapsesById)
            {
                if (synapse.PackId == packId) { toRemove.Add(id); }
            }

            foreach (var id in toRemove)
            {
                _ = _synapsesById.Remove(id);
                _ = _weightSlots.Remove(id);
            }

            if (toRemove.Count > 0) { _index = null; }
            return toRemove.Count;
        }
    }

    public bool Disconnect(SynapseId synapseId)
    {
        lock (_mutationGate)
        {
            if (!_synapsesById.Remove(synapseId)) { return false; }
            _ = _weightSlots.Remove(synapseId);
            _index = null;
            return true;
        }
    }

    public bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse)
        => GetOrBuildIndex().SynapsesById.TryGetValue(synapseId, out synapse);

    public IReadOnlyList<ISynapse> GetSynapses() => GetOrBuildIndex().Synapses;

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
    {
        var index = GetOrBuildIndex();
        if (publisherId is null) { return index.ExternalRoutes; }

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

    private void UpsertWeightSlot(ISynapse synapse)
    {
        if (synapse is IWeightedSynapse weighted)
        {
            _weightSlots[synapse.Id] = new SynapseWeightSlot(weighted.Weight.BaseWeight, weighted.Weight.LearnedDelta);
        }
        else
        {
            _ = _weightSlots.Remove(synapse.Id);
        }
    }

    private void EnforceExcitatoryBudgetLocked(INeuronSpecification sourceSpec, float budget)
    {
        var positiveSum = 0f;
        var slots = new List<SynapseWeightSlot>();
        foreach (var (id, s) in _synapsesById)
        {
            if (!Equals(s.Source, sourceSpec) || !_weightSlots.TryGetValue(id, out var slot)) { continue; }
            var w = slot.EffectiveWeight;
            if (w > 0f) { positiveSum += w; slots.Add(slot); }
        }

        if (positiveSum <= budget) { return; }
        var scale = budget / positiveSum;
        for (var i = 0; i < slots.Count; i++) { slots[i].ScalePositiveEffective(scale); }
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
                new Dictionary<SynapseId, ISynapse>(_synapsesById),
                _weightSlots);
            Volatile.Write(ref _index, rebuilt);
            return rebuilt;
        }
    }
}
