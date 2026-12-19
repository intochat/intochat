using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain.Invocation;
using DigitalBrain.UI;

namespace IntoChat.OS.Apps.Gallery;

internal static class GalleryShowcaseExamples
{
    internal const DynamicallyAccessedMemberTypes ShowcaseMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties;

    internal static IReadOnlyList<Node> ReadExamples(
        string kind,
        [DynamicallyAccessedMembers(ShowcaseMembers)] Type type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var named = type.GetConstructors().SelectMany(ctor => ctor.GetParameters())
            .SelectMany(parameter => parameter.GetCustomAttributes<ShowcaseAttribute>().Select(showcase => (parameter.Name!, showcase)))
            .Concat(type.GetProperties().SelectMany(property => property.GetCustomAttributes<ShowcaseAttribute>().Select(showcase => (property.Name, showcase))));

        List<Node> nodes = [];
        foreach (var (name, showcase) in named)
        {
            if (!seen.Add(showcase.ExampleJson))
            {
                continue;
            }

            var value = JsonNode.Parse(showcase.ExampleJson);
            var json = value is JsonObject whole && whole.ContainsKey("kind")
                ? whole
                : new JsonObject { ["kind"] = kind, [JsonNamingPolicy.CamelCase.ConvertName(name)] = value };
            if (Captured(kind, WithDefaults(type, json)) is { } captured
                && RuntimeProtocol.Deserialize(JsonElement.Parse(captured.ToJsonString()), typeof(Node)) is Node node)
            {
                nodes.Add(node);
            }
        }

        return nodes;
    }

    private static JsonNode? WithDefaults([DynamicallyAccessedMembers(ShowcaseMembers)] Type type, JsonNode? json)
    {
        if (json is not JsonObject node)
        {
            return json;
        }

        foreach (var parameter in type.GetConstructors().SelectMany(ctor => ctor.GetParameters()))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(parameter.Name!);
            if (parameter.HasDefaultValue && !node.ContainsKey(name) && Declared(parameter.DefaultValue) is { } declared)
            {
                node[name] = declared;
            }
        }

        return node;
    }

    private static JsonValue? Declared(object? value) => value switch
    {
        bool flag => JsonValue.Create(flag),
        string text => JsonValue.Create(text),
        int number => JsonValue.Create(number),
        double number => JsonValue.Create(number),
        _ => null,
    };

    private static JsonNode? Captured(string kind, JsonNode? json) => json switch
    {
        JsonObject command when command["target"] is JsonValue target && target.TryGetValue<string>(out _)
            && command["signal"] is JsonValue signal && signal.TryGetValue<string>(out var alias)
            => WrapCapturedCommand(kind, alias, command["args"]?.ToJsonString() ?? "null"),
        JsonObject node => RewriteObject(kind, node),
        JsonArray array => RewriteArray(kind, array),
        _ => json,
    };

    private static JsonObject WrapCapturedCommand(string kind, string alias, string argsJson) => new()
    {
        ["target"] = ".",
        ["signal"] = GalleryPages.ShowcaseCommandSignal,
        ["args"] = JsonSerializer.SerializeToNode(new GalleryShowcaseCommand(kind, alias, argsJson), GalleryJson.Default.GalleryShowcaseCommand),
    };

    private static JsonObject RewriteObject(string kind, JsonObject node)
    {
        foreach (var name in node.Select(property => property.Key).ToArray())
        {
            node[name] = Captured(kind, node[name]?.DeepClone());
        }

        return node;
    }

    private static JsonArray RewriteArray(string kind, JsonArray array)
    {
        for (var i = 0; i < array.Count; i++)
        {
            array[i] = Captured(kind, array[i]?.DeepClone());
        }

        return array;
    }
}
