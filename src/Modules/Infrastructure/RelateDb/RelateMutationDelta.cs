using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.RelateDb;

internal sealed record RelateMutationDelta(
    long Sequence,
    string Cypher,
    Dictionary<string, object?> Parameters,
    long CreatedUnixMs);

internal sealed record RelateDeltaBatch(
    long LastSequence,
    List<RelateMutationDelta> Deltas);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RelateMutationDelta))]
[JsonSerializable(typeof(RelateDeltaBatch))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(List<object?>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(bool))]
internal sealed partial class RelateDeltaJsonContext : JsonSerializerContext;

internal static class RelateDeltaParameters
{
    public static Dictionary<string, object?> Clone(IReadOnlyDictionary<string, object?>? source)
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (source is null) { return copy; }
        foreach (var (key, value) in source)
        {
            copy[key] = value;
        }
        return copy;
    }

    public static Dictionary<string, object?> NormalizeForReplay(Dictionary<string, object?>? source)
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (source is null) { return copy; }
        foreach (var (key, value) in source)
        {
            copy[key] = UnwrapJsonValue(value);
        }
        return copy;
    }

    private static object? UnwrapJsonValue(object? value)
    {
        if (value is not JsonElement element) { return value; }
        return element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var i64) ? i64 : element.GetDouble(),
            JsonValueKind.Array => UnwrapArray(element),
            JsonValueKind.Object => UnwrapObject(element),
            _ => element.GetRawText(),
        };
    }

    private static List<object?> UnwrapArray(JsonElement array)
    {
        var list = new List<object?>(array.GetArrayLength());
        foreach (var item in array.EnumerateArray()) { list.Add(UnwrapJsonValue(item)); }
        return list;
    }

    private static Dictionary<string, object?> UnwrapObject(JsonElement obj)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var prop in obj.EnumerateObject()) { map[prop.Name] = UnwrapJsonValue(prop.Value); }
        return map;
    }
}
