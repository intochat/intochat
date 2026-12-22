using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.State;

public readonly record struct CsrEdge(
    int TargetIndex,
    float Weight,
    SynapseId SynapseId,
    string? SignalType,
    bool IsPlastic);

public sealed class CsrSynapseField
{
    private readonly NeuronId[] _neurons;
    private readonly float[] _thresholds;
    private readonly Dictionary<NeuronId, int> _neuronIndex;
    private readonly int[] _rowOffsets;
    private readonly CsrEdge[] _edges;
    private readonly CsrEdge[] _externalEdges;
    private readonly Dictionary<SynapseId, int[]> _edgeIndicesBySynapse;
    private readonly Dictionary<SynapseId, int[]> _externalIndicesBySynapse;
    private readonly IResonanceSynapse[] _dynamicSynapses;

    private CsrSynapseField(
        NeuronId[] neurons,
        float[] thresholds,
        Dictionary<NeuronId, int> neuronIndex,
        int[] rowOffsets,
        CsrEdge[] edges,
        CsrEdge[] externalEdges,
        Dictionary<SynapseId, int[]> edgeIndicesBySynapse,
        Dictionary<SynapseId, int[]> externalIndicesBySynapse,
        IResonanceSynapse[] dynamicSynapses)
    {
        (_neurons, _thresholds, _neuronIndex) = (neurons, thresholds, neuronIndex);
        (_rowOffsets, _edges, _externalEdges) = (rowOffsets, edges, externalEdges);
        (_edgeIndicesBySynapse, _externalIndicesBySynapse, _dynamicSynapses) = (edgeIndicesBySynapse, externalIndicesBySynapse, dynamicSynapses);
    }

    public ReadOnlySpan<NeuronId> Neurons => _neurons;
    public ReadOnlySpan<float> Thresholds => _thresholds;
    public ReadOnlySpan<CsrEdge> ExternalEdges => _externalEdges;
    public ReadOnlySpan<IResonanceSynapse> DynamicSynapses => _dynamicSynapses;
    public int NeuronCount => _neurons.Length;

    public bool TryGetIndex(NeuronId id, out int index) => _neuronIndex.TryGetValue(id, out index);

    public ReadOnlySpan<CsrEdge> GetRow(int sourceIndex)
        => _edges.AsSpan(_rowOffsets[sourceIndex], _rowOffsets[sourceIndex + 1] - _rowOffsets[sourceIndex]);

    public void PatchWeight(SynapseId id, float newEffectiveWeight)
    {
        if (_edgeIndicesBySynapse.TryGetValue(id, out var edgeIndices))
        {
            for (var i = 0; i < edgeIndices.Length; i++) { _edges[edgeIndices[i]] = _edges[edgeIndices[i]] with { Weight = newEffectiveWeight }; }
        }

        if (_externalIndicesBySynapse.TryGetValue(id, out var extIndices))
        {
            for (var i = 0; i < extIndices.Length; i++) { _externalEdges[extIndices[i]] = _externalEdges[extIndices[i]] with { Weight = newEffectiveWeight }; }
        }
    }

    public static CsrSynapseField Compile(
        BrainId brainId,
        IEnumerable<NeuronId> neurons,
        Func<NeuronId, float> thresholdSelector,
        IEnumerable<ISynapse> synapses)
    {
        var sortedNeurons = SortNeurons(neurons);
        var (neuronIndex, byType, thresholds) = IndexNeurons(sortedNeurons, thresholdSelector);
        var rows = new List<CsrEdge>[sortedNeurons.Length];
        for (var i = 0; i < rows.Length; i++) { rows[i] = []; }
        var external = new List<CsrEdge>();
        var dynamicList = new List<IResonanceSynapse>();

        foreach (var synapse in synapses.OrderBy(static s => s.Id.Value, StringComparer.Ordinal))
        {
            if (synapse is WeightedSynapse weighted)
            {
                AddWeightedEdges(brainId, weighted, sortedNeurons.Length, neuronIndex, byType, rows, external);
            }
            else if (synapse is IResonanceSynapse dynamicSynapse)
            {
                dynamicList.Add(dynamicSynapse);
            }
        }

        var (rowOffsets, edges, edgeMap) = FlattenRows(rows);
        var (extArray, extMap) = FinalizeExternal(external);
        return new CsrSynapseField(sortedNeurons, thresholds, neuronIndex, rowOffsets, edges, extArray, edgeMap, extMap, [.. dynamicList]);
    }

    private static NeuronId[] SortNeurons(IEnumerable<NeuronId> neurons)
    {
        var list = neurons.ToList();
        list.Sort(static (a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(a.Type, b.Type);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Key, b.Key);
        });
        return [.. list];
    }

    private static (Dictionary<NeuronId, int> Index, Dictionary<string, List<int>> ByType, float[] Thresholds) IndexNeurons(
        NeuronId[] sortedNeurons,
        Func<NeuronId, float> thresholdSelector)
    {
        var index = new Dictionary<NeuronId, int>(sortedNeurons.Length);
        var byType = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var thresholds = new float[sortedNeurons.Length];
        for (var i = 0; i < sortedNeurons.Length; i++)
        {
            var id = sortedNeurons[i];
            index[id] = i;
            thresholds[i] = thresholdSelector(id);
            if (!byType.TryGetValue(id.Type, out var bucket)) { byType[id.Type] = bucket = []; }
            bucket.Add(i);
        }

        return (index, byType, thresholds);
    }

    private static void AddWeightedEdges(
        BrainId brainId,
        WeightedSynapse synapse,
        int neuronCount,
        Dictionary<NeuronId, int> neuronIndex,
        Dictionary<string, List<int>> byType,
        List<CsrEdge>[] rows,
        List<CsrEdge> external)
    {
        var targets = ResolveIndices(brainId, synapse.Target, neuronCount, neuronIndex, byType);
        if (targets.Count == 0) { return; }
        if (synapse.Source == NeuronTarget.All) { AppendTargetEdges(external, synapse, targets); }
        var sources = ResolveIndices(brainId, synapse.Source, neuronCount, neuronIndex, byType);
        for (var s = 0; s < sources.Count; s++) { AppendTargetEdges(rows[sources[s]], synapse, targets); }
    }

    private static void AppendTargetEdges(List<CsrEdge> destination, WeightedSynapse synapse, List<int> targets)
    {
        var weight = synapse.EffectiveWeight;
        for (var t = 0; t < targets.Count; t++)
        {
            destination.Add(new CsrEdge(targets[t], weight, synapse.Id, synapse.SignalType, synapse.IsPlastic));
        }
    }

    private static List<int> ResolveIndices(
        BrainId brainId,
        NeuronTarget target,
        int neuronCount,
        Dictionary<NeuronId, int> neuronIndex,
        Dictionary<string, List<int>> byType)
    {
        if (target.Type is not null && target.Key is not null)
        {
            return neuronIndex.TryGetValue(new NeuronId(brainId, target.Type, target.Key), out var idx) ? [idx] : [];
        }

        if (target.Type is not null)
        {
            return byType.TryGetValue(target.Type, out var bucket) ? bucket : [];
        }

        var all = new List<int>(neuronCount);
        for (var i = 0; i < neuronCount; i++) { all.Add(i); }
        return all;
    }

    private static (int[] RowOffsets, CsrEdge[] Edges, Dictionary<SynapseId, int[]> Map) FlattenRows(List<CsrEdge>[] rows)
    {
        var offsets = new int[rows.Length + 1];
        var total = 0;
        for (var i = 0; i < rows.Length; i++) { offsets[i] = total; total += rows[i].Count; }
        offsets[rows.Length] = total;

        var edges = new CsrEdge[total];
        var map = new Dictionary<SynapseId, List<int>>();
        var pos = 0;
        for (var r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            for (var c = 0; c < row.Count; c++)
            {
                edges[pos] = row[c];
                TrackIndex(map, row[c].SynapseId, pos++);
            }
        }

        return (offsets, edges, FreezeIndexMap(map));
    }

    private static (CsrEdge[] External, Dictionary<SynapseId, int[]> Map) FinalizeExternal(List<CsrEdge> external)
    {
        var array = external.ToArray();
        var map = new Dictionary<SynapseId, List<int>>();
        for (var i = 0; i < array.Length; i++) { TrackIndex(map, array[i].SynapseId, i); }
        return (array, FreezeIndexMap(map));
    }

    private static void TrackIndex(Dictionary<SynapseId, List<int>> map, SynapseId id, int index)
    {
        if (!map.TryGetValue(id, out var list)) { map[id] = list = []; }
        list.Add(index);
    }

    private static Dictionary<SynapseId, int[]> FreezeIndexMap(Dictionary<SynapseId, List<int>> map)
    {
        var frozen = new Dictionary<SynapseId, int[]>(map.Count);
        foreach (var (id, list) in map) { frozen[id] = [.. list]; }
        return frozen;
    }
}
