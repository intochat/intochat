using IntoChat.Software.UI.Contracts;
using IntoChat.Software.UI.Internal;
using IntoChat.Sdk.UI;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntoChat.Software.UI.Internal;

internal static class ViewArgs
{
    public const string By = "by";
    public const string Value = "value";

    public static void RequireUnreserved(JsonElement? args, string? value)
    {
        if (args is not { ValueKind: JsonValueKind.Object } given) { return; }
        foreach (var member in given.EnumerateObject())
        {
            if (string.Equals(member.Name, By, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A view's command cannot declare \"by\": only the edge names who acted.");
            }
            if (value is not null && member.Value.ValueKind != JsonValueKind.Null && string.Equals(member.Name, Value, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("A view's command already declares \"value\"; a field's text cannot replace it.");
            }
        }
    }

    public static JsonElement Stamped(JsonElement? args, string? value, string? by)
    {
        var joined = value is null ? args : WithValue(args, value);
        if (joined is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) } positional) { return positional; }
        var payload = joined is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) ?? [] : new JsonObject();
        foreach (var declared in payload.Select(kv => kv.Key).Where(k => string.Equals(k, By, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            payload.Remove(declared);
        }
        if (by is not null) { payload[By] = by; }
        using var doc = JsonDocument.Parse(payload.ToJsonString());
        return doc.RootElement.Clone();
    }

    public static JsonElement WithValue(JsonElement? args, string value)
    {
        RequireUnreserved(args, value);
        if (args is { ValueKind: JsonValueKind.Array } array)
        {
            var items = JsonArray.Create(array) ?? [];
            items.Add((JsonNode?)JsonValue.Create(value));
            using var arrDoc = JsonDocument.Parse(items.ToJsonString());
            return arrDoc.RootElement.Clone();
        }

        var payload = args is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) ?? [] : new JsonObject();
        foreach (var existing in payload.Select(kv => kv.Key).Where(k => string.Equals(k, Value, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            payload.Remove(existing);
        }
        if (args is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Undefined) } other)
        {
            payload["args"] = JsonNode.Parse(other.GetRawText());
        }
        payload["value"] = value;
        using var objDoc = JsonDocument.Parse(payload.ToJsonString());
        return objDoc.RootElement.Clone();
    }
}
