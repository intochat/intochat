using System.Text.Json;

namespace DigitalBrain.Testing;

internal static class AppSessionViewInspector
{
    private static readonly HashSet<string> TextProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "text",
        "title",
        "label",
        "value",
        "subtitle",
        "message",
        "description",
        "placeholder",
        "content",
        "heading",
        "caption",
        "badge",
        "uiValue",
    };

    internal static JsonElement? FindNodeByKey(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            return FindInObject(element, key);
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in element.EnumerateArray())
        {
            if (FindNodeByKey(item, key) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    internal static string ExtractRenderedText(JsonElement view)
    {
        var parts = new List<string>();
        CollectText(view, parts);
        return string.Join(" | ", parts);
    }

    private static JsonElement? FindInObject(JsonElement element, string key)
    {
        if (element.TryGetProperty("key", out var keyProp)
            && keyProp.ValueKind == JsonValueKind.String
            && string.Equals(keyProp.GetString(), key, StringComparison.Ordinal))
        {
            return element;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array
                && FindNodeByKey(property.Value, key) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static void CollectText(JsonElement element, List<string> parts)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectText(item, parts);
            }
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            CollectProperty(property, parts);
        }
    }

    private static void CollectProperty(JsonProperty property, List<string> parts)
    {
        if (property.Value.ValueKind == JsonValueKind.String && TextProperties.Contains(property.Name))
        {
            var text = property.Value.GetString();
            if (!string.IsNullOrEmpty(text))
            {
                parts.Add(text);
            }
            return;
        }

        if (property.Value.ValueKind == JsonValueKind.Array
            && string.Equals(property.Name, "rows", StringComparison.OrdinalIgnoreCase))
        {
            CollectTableRows(property.Value, parts);
            return;
        }

        if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
        {
            CollectText(property.Value, parts);
        }
    }

    private static void CollectTableRows(JsonElement rows, List<string> parts)
    {
        foreach (var item in rows.EnumerateArray())
        {
            switch (item.ValueKind)
            {
                case JsonValueKind.String:
                    var text = item.GetString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        parts.Add(text);
                    }
                    break;
                case JsonValueKind.Array:
                    CollectTableRows(item, parts);
                    break;
                case JsonValueKind.Object:
                    CollectText(item, parts);
                    break;
            }
        }
    }
}
