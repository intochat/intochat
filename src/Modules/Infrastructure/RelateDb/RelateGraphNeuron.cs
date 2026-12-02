using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.RelateDb;

/// <summary>
/// Neuron facade over its own brain's embedded RelateDB store so scripts and neurons can run parameterized Cypher 25
/// queries over the standard neuron boundary.
/// </summary>
[Neuron(IRelateGraph.TypeName)]
internal sealed class RelateGraphNeuron(IRelateGraphs graphs) : Neuron, IRelateGraph
{
    internal static readonly TimeSpan DefaultQueryTimeout = TimeSpan.FromSeconds(10);

    private IRelateGraphStore Graph => graphs.For(Id.Brain);

    public bool IsAvailable => Graph.IsAvailable;

    public string? UnavailableReason => Graph.UnavailableReason;

    public async Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default)
    {
        CypherReadOnlyValidator.EnsureReadOnly(cypher);
        var boundedRows = Math.Clamp(maxRows, 1, 10_000);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Graph.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(boundedRows, AllowWrites: false), timeout.Token)
            .WaitAsync(timeout.Token);
    }

    public async Task<RelateQueryResult> Mutate(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Graph.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(1000, AllowWrites: true), timeout.Token)
            .WaitAsync(timeout.Token);
    }

    public Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
        => Graph.QueryAsync(cypher, parameters, ct);

    public Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default)
        => Graph.QueryBoundedAsync(cypher, parameters, bounds, ct);

    public Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
        => Graph.UpsertNodeAsync(label, keyProperty, keyValue, properties, ct);

    public Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
        => Graph.UpsertRelationshipAsync(
            fromLabel,
            fromKeyProperty,
            fromKeyValue,
            relationshipType,
            toLabel,
            toKeyProperty,
            toKeyValue,
            properties,
            ct);

    public Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
        => Graph.SnapshotAsync(maxNodes, maxRelationships, ct);

    public void Dispose()
    {
        // The store belongs to the host's RelateGraphs, not to this activation.
    }
}
