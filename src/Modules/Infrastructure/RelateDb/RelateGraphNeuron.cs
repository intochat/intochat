using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.RelateDb;

/// <summary>
/// Neuron facade over the brain host's embedded <see cref="IRelateGraph"/> singleton so scripts and
/// neurons can run parameterized Cypher 25 queries over the standard neuron boundary.
/// </summary>
[Neuron(IRelateGraph.TypeName)]
internal sealed class RelateGraphNeuron(IRelateGraph graph) : Neuron, IRelateGraph
{
    public bool IsAvailable => graph.IsAvailable;

    public string? UnavailableReason => graph.UnavailableReason;

    public Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
        => graph.QueryAsync(cypher, parameters, ct);

    public Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default)
        => graph.QueryBoundedAsync(cypher, parameters, bounds, ct);

    public Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
        => graph.UpsertNodeAsync(label, keyProperty, keyValue, properties, ct);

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
        => graph.UpsertRelationshipAsync(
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
        => graph.SnapshotAsync(maxNodes, maxRelationships, ct);

    public void Dispose()
    {
        // Lifetime is managed by the host DI singleton, not by neuron activation.
    }
}
