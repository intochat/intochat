using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Placement;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace DigitalBrain.Runtime.Orleans.Topology;

[Alias("digitalbrain.graph")]
public interface IBrainGraph : IGrainWithStringKey
{
    [ReadOnly]
    Task<SynapseEdge[]> GetSynapsesAsync(CancellationToken ct = default);

    Task ConnectAsync(SynapseEdge edge, CancellationToken ct = default);

    Task<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default);

    Task<SynapseEdge[]> MatchAndRecordAsync(CauseId cause, string signalTypeName, string? signalFullName, CancellationToken ct = default);

    Task<bool> ReinforceAsync(CauseId cause, Outcome outcome, CancellationToken ct = default);
}

[BrainAffinePlacement]
[GrainType("brain.graph")]
public sealed class BrainGraphGrain(
    [PersistentState("graph", BrainStorage.Store)] IPersistentState<SynapseTable> state)
    : Grain, IBrainGraph
{
    private readonly Dictionary<SynapseId, SynapseEdge> _edgesById = [];
    private CsrSynapseField? _field;

    private SynapseTable Table => state.State ??= new SynapseTable();

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        RebuildField();
    }

    public Task<SynapseEdge[]> GetSynapsesAsync(CancellationToken ct = default)
        => Task.FromResult(Table.ToArray());

    public async Task ConnectAsync(SynapseEdge edge, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edge);
        Table.Upsert(edge);
        RebuildField();
        await state.WriteStateAsync(ct);
    }

    public async Task<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        if (!Table.Remove(id))
        {
            return false;
        }

        RebuildField();
        await state.WriteStateAsync(ct);
        return true;
    }

    public Task<SynapseEdge[]> MatchAndRecordAsync(
        CauseId cause,
        string signalTypeName,
        string? signalFullName,
        CancellationToken ct = default)
    {
        var field = _field ?? RebuildField();
        if (field.NeuronCount == 0)
        {
            return Task.FromResult<SynapseEdge[]>([]);
        }

        var vetoed = new bool[field.NeuronCount];
        var candidates = new List<(int TargetIndex, SynapseId SynapseId)>();

        ScanEdges(field.ExternalEdges, signalTypeName, signalFullName, vetoed, candidates);
        for (var i = 0; i < field.NeuronCount; i++)
        {
            ScanEdges(field.GetRow(i), signalTypeName, signalFullName, vetoed, candidates);
        }

        var matched = CollectMatched(vetoed, candidates);
        if (matched.Count > 0)
        {
            Table.RecordTrace(cause, matched);
        }

        return Task.FromResult<SynapseEdge[]>([.. matched]);
    }

    public async Task<bool> ReinforceAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        if (!Table.ApplyStdp(cause, outcome))
        {
            return false;
        }

        PatchWeights();
        await state.WriteStateAsync(ct);
        return true;
    }

    private CsrSynapseField RebuildField()
    {
        var brainId = new BrainId(this.GetPrimaryKeyString());
        var neurons = new HashSet<NeuronId>();
        var synapses = new List<ISynapse>(Table.Edges.Count);
        _edgesById.Clear();

        foreach (var edge in Table.Edges)
        {
            _edgesById[edge.Id] = edge;
            AddNeuronIfSpecific(brainId, edge.Source, neurons);
            AddNeuronIfSpecific(brainId, edge.Target, neurons);
            synapses.Add(ToWeightedSynapse(edge));
        }

        _field = CsrSynapseField.Compile(brainId, neurons, static _ => 0f, synapses);
        return _field;
    }

    private void PatchWeights()
    {
        var field = _field ?? RebuildField();
        foreach (var edge in Table.Edges)
        {
            _edgesById[edge.Id] = edge;
            field.PatchWeight(edge.Id, edge.EffectiveWeight);
        }
    }

    private List<SynapseEdge> CollectMatched(
        bool[] vetoed,
        List<(int TargetIndex, SynapseId SynapseId)> candidates)
    {
        var seen = new HashSet<SynapseId>();
        var matched = new List<SynapseEdge>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var (targetIndex, synapseId) = candidates[i];
            if (vetoed[targetIndex] || !seen.Add(synapseId)) { continue; }
            if (_edgesById.TryGetValue(synapseId, out var synapseEdge))
            {
                matched.Add(synapseEdge);
            }
        }

        return matched;
    }

    private static void ScanEdges(
        ReadOnlySpan<CsrEdge> edges,
        string signalTypeName,
        string? signalFullName,
        bool[] vetoed,
        List<(int TargetIndex, SynapseId SynapseId)> candidates)
    {
        for (var i = 0; i < edges.Length; i++)
        {
            var edge = edges[i];
            if (!SignalMatches(edge.SignalType, signalTypeName, signalFullName)) { continue; }
            if (edge.Weight <= CsrSynapseField.HardInhibitionThreshold)
            {
                vetoed[edge.TargetIndex] = true;
            }
            else if (edge.Weight > 0f)
            {
                candidates.Add((edge.TargetIndex, edge.SynapseId));
            }
        }
    }

    private static bool SignalMatches(string? edgeSignalType, string signalTypeName, string? signalFullName)
        => string.IsNullOrWhiteSpace(edgeSignalType)
           || string.Equals(edgeSignalType, signalTypeName, StringComparison.Ordinal)
           || (signalFullName is not null && string.Equals(edgeSignalType, signalFullName, StringComparison.Ordinal));

    private static void AddNeuronIfSpecific(BrainId brainId, NeuronTarget target, HashSet<NeuronId> neurons)
    {
        if (target.Type is not null && target.Key is not null)
        {
            neurons.Add(new NeuronId(brainId, target.Type, target.Key));
        }
    }

    private static WeightedSynapse ToWeightedSynapse(SynapseEdge edge)
        => new(
            edge.Id,
            edge.Source,
            edge.Target,
            Math.Clamp(edge.BaseWeight, -1f, 1f),
            Math.Clamp(edge.PersonalDelta, -2f, 2f),
            edge.IsPlastic,
            edge.SignalType);
}
