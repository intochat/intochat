using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.RelateDb;

[Neuron(IRelateGraphRead.TypeName)]
internal sealed class RelateGraphReadNeuron : Neuron, IRelateGraphRead
{
    internal static readonly TimeSpan DefaultQueryTimeout = TimeSpan.FromSeconds(10);
    private const int MaxBoundedRows = 500;
    private const int MaxSnapshotNodes = 500;
    private const int MaxSnapshotRelationships = 1_000;

    private IRelateGraph Primary => Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);

    public async Task<RelateQueryResult> QueryRead(
        string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 100, CancellationToken ct = default)
    {
        RequireSameBrain();
        CypherReadOnlyValidator.EnsureReadOnly(cypher);
        var boundedRows = Math.Clamp(maxRows, 1, MaxBoundedRows);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Primary.QueryRead(cypher, parameters, boundedRows, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
    }

    public async Task<RelateGraphSnapshot> Snapshot(int maxNodes = 100, int maxRelationships = 200, CancellationToken ct = default)
    {
        RequireSameBrain();
        var boundedNodes = Math.Clamp(maxNodes, 1, MaxSnapshotNodes);
        var boundedRels = Math.Clamp(maxRelationships, 1, MaxSnapshotRelationships);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Primary.SnapshotAsync(boundedNodes, boundedRels, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
    }
}
