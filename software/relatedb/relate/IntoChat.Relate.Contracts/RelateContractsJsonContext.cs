using System.Text.Json.Serialization;

namespace IntoChat.Modules.RelateDb;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RelateQueryResult))]
[JsonSerializable(typeof(RelateQueryBounds))]
[JsonSerializable(typeof(RelateGraphNode))]
[JsonSerializable(typeof(RelateGraphRelationship))]
[JsonSerializable(typeof(RelateGraphSnapshot))]
[JsonSerializable(typeof(RelateGraphMutated))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, object?>))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(IReadOnlyList<IReadOnlyDictionary<string, object?>>))]
[JsonSerializable(typeof(IReadOnlyList<RelateGraphNode>))]
[JsonSerializable(typeof(IReadOnlyList<RelateGraphRelationship>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, int>))]
public sealed partial class RelateContractsJsonContext : JsonSerializerContext;
