using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Kernel.AspireServer;

internal sealed record RelateGraphNodeWire(
    string ElementId,
    IReadOnlyList<string> Labels,
    JsonObject Properties);

internal sealed record RelateGraphRelationshipWire(
    string ElementId,
    string Type,
    string StartNodeElementId,
    string EndNodeElementId,
    JsonObject Properties);

internal sealed record RelateGraphSnapshotWire(
    RelateGraphNodeWire[] Nodes,
    RelateGraphRelationshipWire[] Relationships,
    IReadOnlyDictionary<string, int> LabelCounts,
    bool IsAvailable,
    string? UnavailableReason);

internal sealed record RelateQueryCountersWire(
    int NodesCreated,
    int NodesDeleted,
    int RelationshipsCreated,
    int RelationshipsDeleted,
    int PropertiesSet);

internal sealed record RelateQueryResultWire(
    bool Succeeded,
    IReadOnlyList<string> Columns,
    JsonObject[] Rows,
    bool Truncated,
    double ElapsedMs,
    RelateQueryCountersWire Counters,
    string? Error);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(RelateGraphSnapshotWire))]
[JsonSerializable(typeof(RelateQueryResultWire))]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class KernelAotJsonContext : JsonSerializerContext
{
    internal static JsonObject ToJsonObject(IReadOnlyDictionary<string, object?> map)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in map)
        {
            obj[key] = ToJsonNode(value);
        }

        return obj;
    }

    private static JsonNode? ToJsonNode(object? value) => value switch
    {
        null => null,
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        float f => float.IsFinite(f) ? JsonValue.Create(f) : JsonValue.Create(f.ToString(CultureInfo.InvariantCulture)),
        double d => double.IsFinite(d) ? JsonValue.Create(d) : JsonValue.Create(d.ToString(CultureInfo.InvariantCulture)),
        decimal m => JsonValue.Create(m),
        JsonElement elem => JsonNode.Parse(elem.GetRawText()),
        IReadOnlyDictionary<string, object?> roDict => ToJsonObject(roDict),
        IDictionary dict => DictionaryToJsonObject(dict),
        IEnumerable seq => EnumerableToJsonArray(seq),
        _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
    };

    private static JsonObject DictionaryToJsonObject(IDictionary dict)
    {
        var obj = new JsonObject();
        foreach (DictionaryEntry entry in dict)
        {
            var key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty;
            obj[key] = ToJsonNode(entry.Value);
        }

        return obj;
    }

    private static JsonArray EnumerableToJsonArray(IEnumerable seq)
    {
        var arr = new JsonArray();
        foreach (var item in seq)
        {
            arr.Add(ToJsonNode(item));
        }

        return arr;
    }
}
