using System.Text.Json;
using DigitalBrain.Contracts;

namespace IntoChat.SoftwareEngineering.Contracts;

/// <summary>
/// Component-local typed proxy contract targeting <c>relate.graph/default</c> over JSON invocation
/// so <c>IntoChat.SoftwareEngineering</c> stays decoupled from <c>IntoChat.OS.Modules.Infrastructure</c>.
/// </summary>
[NeuronAlias("relate.graph"), DefaultNeuronType("relate.graph"), DefaultNeuronKey(DefaultKey)]
internal interface ISweRelateGraphProxy
{
    const string DefaultKey = "default";

    [ReadOnlyCall, Interleaves]
    Task<SweRelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, string?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default);

    Task<SweRelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        string keyValue,
        IReadOnlyDictionary<string, string?>? properties = null,
        CancellationToken ct = default);

    Task<SweRelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default);
}

public sealed record SweRelateQueryResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<Dictionary<string, JsonElement>> Rows,
    double ElapsedMs,
    long NodesCreated = 0,
    long NodesDeleted = 0,
    long RelationshipsCreated = 0,
    long RelationshipsDeleted = 0,
    long PropertiesSet = 0,
    string? Error = null,
    bool Truncated = false)
{
    public bool Succeeded => Error is null;
}

public sealed record SweRelateGraphNode(
    string ElementId,
    IReadOnlyList<string> Labels,
    Dictionary<string, JsonElement> Properties);

public sealed record SweRelateGraphRelationship(
    string ElementId,
    string Type,
    string StartNodeElementId,
    string EndNodeElementId,
    Dictionary<string, JsonElement> Properties);

public sealed record SweRelateGraphSnapshot(
    IReadOnlyList<SweRelateGraphNode> Nodes,
    IReadOnlyList<SweRelateGraphRelationship> Relationships,
    Dictionary<string, int> LabelCounts,
    bool IsAvailable,
    string? UnavailableReason = null);
