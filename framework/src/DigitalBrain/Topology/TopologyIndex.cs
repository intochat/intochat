using DigitalBrain.Specifications;
using DigitalBrain.Vectors;

namespace DigitalBrain.Topology;

internal readonly record struct IndexedSynapse(ISynapse Synapse, SynapseWeightSlot? WeightSlot, NeuronDescriptor[] Targets);

internal sealed record TopologyIndex(
    NeuronDescriptor[] Neurons,
    Dictionary<NeuronId, NeuronDescriptor> NeuronsById,
    ISynapse[] Synapses,
    Dictionary<SynapseId, ISynapse> SynapsesById,
    Dictionary<(NeuronType, NeuronKey), List<IndexedSynapse>> ByExactAddress,
    Dictionary<NeuronType, List<IndexedSynapse>> ByNeuronType,
    IndexedSynapse[] General,
    SynapseRoute[] ExternalRoutes)
{
    public static TopologyIndex Build(
        Dictionary<NeuronId, NeuronDescriptor> neuronsById,
        Dictionary<SynapseId, ISynapse> synapsesById,
        Dictionary<SynapseId, SynapseWeightSlot> weightSlots)
    {
        NeuronDescriptor[] neurons = [.. neuronsById.Values];
        ISynapse[] synapses = [.. synapsesById.Values];
        var byExact = new Dictionary<(NeuronType, NeuronKey), List<IndexedSynapse>>();
        var byType = new Dictionary<NeuronType, List<IndexedSynapse>>();
        var general = new List<IndexedSynapse>();
        var external = new List<SynapseRoute>();

        foreach (var synapse in synapses)
        {
            _ = weightSlots.TryGetValue(synapse.Id, out var slot);
            var entry = new IndexedSynapse(synapse, slot, ResolveTargets(synapse, neurons));
            BucketSynapse(entry, byExact, byType, general, external);
        }

        return new TopologyIndex(neurons, neuronsById, synapses, synapsesById, byExact, byType, [.. general], [.. external]);
    }

    public static void AppendMatchingRoutes(
        IReadOnlyList<IndexedSynapse> candidates,
        NeuronId sourceId,
        EmbeddingVector? meaning,
        List<SynapseRoute> destination)
    {
        for (var i = 0; i < candidates.Count; i++)
        {
            var item = candidates[i];
            if (!item.Synapse.Source.IsSatisfiedBy(sourceId, meaning)) { continue; }
            foreach (var target in item.Targets)
            {
                if (target.Id != sourceId) { destination.Add(new SynapseRoute(item.Synapse, target, item.WeightSlot)); }
            }
        }
    }

    private static NeuronDescriptor[] ResolveTargets(ISynapse synapse, NeuronDescriptor[] neurons)
    {
        var list = new List<NeuronDescriptor>();
        foreach (var target in neurons)
        {
            if (synapse.Target.IsSatisfiedBy(target.Id, target.Meaning)) { list.Add(target); }
        }

        return [.. list];
    }

    private static void BucketSynapse(
        IndexedSynapse entry,
        Dictionary<(NeuronType, NeuronKey), List<IndexedSynapse>> byExact,
        Dictionary<NeuronType, List<IndexedSynapse>> byType,
        List<IndexedSynapse> general,
        List<SynapseRoute> external)
    {
        if (entry.Synapse.Source.MatchesExternalStimulus)
        {
            foreach (var target in entry.Targets) { external.Add(new SynapseRoute(entry.Synapse, target, entry.WeightSlot)); }
        }

        if (entry.Synapse.Source is NeuronAddressSpecification addr)
        {
            AddToBucket(byExact, (addr.NeuronType, addr.Key), entry);
        }
        else if (entry.Synapse.Source is NeuronTypeSpecification typeSpec)
        {
            AddToBucket(byType, typeSpec.NeuronType, entry);
        }
        else
        {
            general.Add(entry);
        }
    }

    private static void AddToBucket<TKey>(Dictionary<TKey, List<IndexedSynapse>> map, TKey key, IndexedSynapse entry)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list)) { list = []; map[key] = list; }
        list.Add(entry);
    }
}
