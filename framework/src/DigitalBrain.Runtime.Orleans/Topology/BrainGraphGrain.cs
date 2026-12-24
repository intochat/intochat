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
    private SynapseTable Table => state.State ??= new SynapseTable();

    public Task<SynapseEdge[]> GetSynapsesAsync(CancellationToken ct = default)
        => Task.FromResult(Table.ToArray());

    public async Task ConnectAsync(SynapseEdge edge, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edge);
        Table.Upsert(edge);
        await state.WriteStateAsync(ct);
    }

    public async Task<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        if (!Table.Remove(id))
        {
            return false;
        }

        await state.WriteStateAsync(ct);
        return true;
    }

    public Task<SynapseEdge[]> MatchAndRecordAsync(
        CauseId cause,
        string signalTypeName,
        string? signalFullName,
        CancellationToken ct = default)
    {
        var table = Table;
        if (table.Edges.Count == 0)
        {
            return Task.FromResult<SynapseEdge[]>([]);
        }

        var matched = new List<SynapseEdge>();
        for (var i = 0; i < table.Edges.Count; i++)
        {
            var edge = table.Edges[i];
            if (edge.EffectiveWeight <= 0f) { continue; }
            if (string.IsNullOrWhiteSpace(edge.SignalType)
                || string.Equals(edge.SignalType, signalTypeName, StringComparison.Ordinal)
                || (signalFullName is not null && string.Equals(edge.SignalType, signalFullName, StringComparison.Ordinal)))
            {
                matched.Add(edge);
            }
        }

        if (matched.Count > 0)
        {
            table.RecordTrace(cause, matched);
        }

        return Task.FromResult<SynapseEdge[]>([.. matched]);
    }

    public async Task<bool> ReinforceAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        if (!Table.ApplyStdp(cause, outcome))
        {
            return false;
        }

        await state.WriteStateAsync(ct);
        return true;
    }
}
