using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Data;

namespace RelateDb.Software.Relate.Internal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string?>))]
internal sealed partial class RelateGraphPropsJsonContext : JsonSerializerContext;

internal interface IGraphStore : IAsyncDisposable
{
    string BackendName { get; }

    Task<GraphQueryResult> QueryReadAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        int maxRows,
        CancellationToken ct = default);

    Task<GraphQueryResult> MutateAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken ct = default);

    Task<GraphQueryResult> UpsertNodeAsync(
        BrainId brain,
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken ct = default);

    Task<GraphQueryResult> UpsertRelationshipAsync(
        BrainId brain,
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken ct = default);

    Task<GraphSnapshot> SnapshotAsync(
        BrainId brain,
        int maxNodes,
        int maxRelationships,
        CancellationToken ct = default);

    Task<string[]> ExpandNeighborIdsAsync(
        BrainId brain,
        string memoryId,
        int kHops,
        CancellationToken ct = default);

    Task FlushCheckpointAsync(BrainId brain, CancellationToken ct = default);
}
