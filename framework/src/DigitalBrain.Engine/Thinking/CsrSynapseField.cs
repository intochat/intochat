using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public readonly record struct CsrEdge(
    int TargetIndex,
    float Weight,
    SynapseId SynapseId,
    string? SignalType,
    bool IsPlastic);

public sealed class CsrSynapseField
{
    public static CsrSynapseField Empty { get; } = new(
        [],
        new Dictionary<NeuronId, int>(),
        [],
        [],
        [],
        []);

    private CsrSynapseField(
        NeuronId[] neurons,
        Dictionary<NeuronId, int> neuronIndex,
        int[] rowOffsets,
        CsrEdge[] edges,
        CsrEdge[] externalEdges,
        IResonanceSynapse[] dynamicSynapses)
    {
        Neurons = neurons;
        NeuronIndex = neuronIndex;
        RowOffsets = rowOffsets;
        Edges = edges;
        ExternalEdges = externalEdges;
        DynamicSynapses = dynamicSynapses;
    }

    public NeuronId[] Neurons { get; }
    public Dictionary<NeuronId, int> NeuronIndex { get; }
    public int[] RowOffsets { get; }
    public CsrEdge[] Edges { get; }
    public CsrEdge[] ExternalEdges { get; }
    public IResonanceSynapse[] DynamicSynapses { get; }

    public ReadOnlySpan<CsrEdge> GetOutgoing(int sourceIndex)
        => Edges.AsSpan(RowOffsets[sourceIndex], RowOffsets[sourceIndex + 1] - RowOffsets[sourceIndex]);

    public static CsrSynapseField Compile(
        IReadOnlyCollection<NeuronId> neurons,
        IReadOnlyCollection<ISynapse> synapses)
    {
        var ordered = neurons.OrderBy(static n => n.ToString(), StringComparer.Ordinal).ToArray();
        var index = new Dictionary<NeuronId, int>(ordered.Length);
        var rows = new List<CsrEdge>[ordered.Length];
        for (var i = 0; i < ordered.Length; i++) { index[ordered[i]] = i; rows[i] = []; }

        var external = new List<CsrEdge>();
        var dynamic = new List<IResonanceSynapse>();
        foreach (var synapse in synapses.OrderBy(static s => s.Id.Value, StringComparer.Ordinal))
        {
            if (synapse is WeightedSynapse weighted) { AddWeightedEdges(weighted, ordered, rows, external); }
            else if (synapse is IResonanceSynapse resonance) { dynamic.Add(resonance); }
        }

        var (offsets, flat) = FlattenRows(rows);
        return new CsrSynapseField(ordered, index, offsets, flat, [.. external], [.. dynamic]);
    }

    private static (int[] Offsets, CsrEdge[] Flat) FlattenRows(List<CsrEdge>[] rows)
    {
        var offsets = new int[rows.Length + 1];
        var total = 0;
        for (var i = 0; i < rows.Length; i++) { offsets[i] = total; total += rows[i].Count; }
        offsets[rows.Length] = total;
        var flat = new CsrEdge[total];
        for (var i = 0; i < rows.Length; i++) { rows[i].CopyTo(flat, offsets[i]); }
        return (offsets, flat);
    }

    private static void AddWeightedEdges(
        WeightedSynapse synapse,
        NeuronId[] ordered,
        List<CsrEdge>[] rows,
        List<CsrEdge> external)
    {
        var weight = synapse.EffectiveWeight;
        var isWildcardSource = synapse.Source == NeuronTarget.All;
        for (var targetIdx = 0; targetIdx < ordered.Length; targetIdx++)
        {
            if (!synapse.Target.Matches(ordered[targetIdx])) { continue; }
            var edge = new CsrEdge(targetIdx, weight, synapse.Id, synapse.SignalType, synapse.IsPlastic);
            if (isWildcardSource)
            {
                external.Add(edge);
            }

            for (var sourceIdx = 0; sourceIdx < ordered.Length; sourceIdx++)
            {
                if (synapse.Source.Matches(ordered[sourceIdx]))
                {
                    rows[sourceIdx].Add(edge);
                }
            }
        }
    }
}
