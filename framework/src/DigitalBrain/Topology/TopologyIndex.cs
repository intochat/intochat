using DigitalBrain.Specifications;
using DigitalBrain.Vectors;

namespace DigitalBrain.Topology;

internal sealed class SynapseCell(ISynapse synapse)
{
    public volatile ISynapse Synapse = synapse;
}

internal readonly record struct IndexedSynapse(SynapseCell Cell, NeuronDescriptor[] Targets);

internal readonly record struct ExternalRouteEntry(SynapseCell Cell, NeuronDescriptor Target);

internal sealed record TopologyIndex(
    NeuronDescriptor[] Neurons,
    Dictionary<NeuronId, NeuronDescriptor> NeuronsById,
    SynapseCell[] Cells,
    Dictionary<SynapseId, SynapseCell> CellsById,
    Dictionary<(NeuronType, NeuronKey), List<IndexedSynapse>> ByExactAddress,
    Dictionary<NeuronType, List<IndexedSynapse>> ByNeuronType,
    IndexedSynapse[] General,
    ExternalRouteEntry[] ExternalRoutes)
{
    public static TopologyIndex Build(
        Dictionary<NeuronId, NeuronDescriptor> neuronsById,
        Dictionary<SynapseId, ISynapse> synapsesById)
    {
        NeuronDescriptor[] neurons = [.. neuronsById.Values];
        var cells = new SynapseCell[synapsesById.Count];
        var cellsById = new Dictionary<SynapseId, SynapseCell>(synapsesById.Count);
        var byExact = new Dictionary<(NeuronType, NeuronKey), List<IndexedSynapse>>();
        var byType = new Dictionary<NeuronType, List<IndexedSynapse>>();
        var general = new List<IndexedSynapse>();
        var external = new List<ExternalRouteEntry>();

        var idx = 0;
        foreach (var synapse in synapsesById.Values)
        {
            var cell = new SynapseCell(synapse);
            cells[idx++] = cell;
            cellsById.Add(synapse.Id, cell);
            var entry = new IndexedSynapse(cell, ResolveTargets(synapse, neurons));
            BucketSynapse(entry, byExact, byType, general, external);
        }

        return new TopologyIndex(neurons, neuronsById, cells, cellsById, byExact, byType, [.. general], [.. external]);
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
            var synapse = item.Cell.Synapse;
            if (!synapse.Source.IsSatisfiedBy(sourceId, meaning)) { continue; }
            foreach (var target in item.Targets)
            {
                if (target.Id != sourceId) { destination.Add(new SynapseRoute(synapse, target)); }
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
        List<ExternalRouteEntry> external)
    {
        var source = entry.Cell.Synapse.Source;
        if (source.MatchesExternalStimulus)
        {
            foreach (var target in entry.Targets) { external.Add(new ExternalRouteEntry(entry.Cell, target)); }
        }

        if (source is NeuronAddressSpecification addr)
        {
            AddToBucket(byExact, (addr.NeuronType, addr.Key), entry);
        }
        else if (source is NeuronTypeSpecification typeSpec)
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
