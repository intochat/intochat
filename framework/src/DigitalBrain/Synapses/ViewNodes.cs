using System.Text.Json;
using System.Text.Json.Nodes;

namespace DigitalBrain.Units;

// Walks a view's wire JSON: every object with a "key" and either a "kind" or an action member (command, intent, resolve, onSubmit) is addressable;
// its "command" ({target, signal, args}) is what it sends. A stored view's legacy emits are commands once it is loaded (LegacyViewJson).
internal static class ViewNodes
{
    // The full name of the view model's root record, which the core does not reference.
    public const string ViewType = "DigitalBrain.UI.View";

    // The first node, depth first, whose "key" is the key; command and args objects are not searched.
    public static JsonElement? Find(JsonElement root, string key)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == key
                    && (Has(element, "kind", JsonValueKind.String) || CarriesAction(element))) { return element; }
                if (IsChildControlRef(element, key)) { return element; }
                // A command (and its args) is data, not view: a "key" inside it names no node.
                foreach (var property in element.EnumerateObject().Reverse().Where(p => p.Name is not ("command" or "close" or "onSubmit" or "args"))) { pending.Push(property.Value); }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray().Reverse()) { pending.Push(item); }
            }
        }

        return null;
    }

    private static bool IsChildControlRef(JsonElement element, string key)
        => element.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == "neuronRef"
            && element.TryGetProperty("refKind", out var refKind) && refKind.ValueKind == JsonValueKind.String && refKind.GetString() == "child"
            && element.TryGetProperty("neuronUri", out var uri) && uri.ValueKind == JsonValueKind.String && uri.GetString() is { } raw
            && raw.EndsWith("/" + key, StringComparison.Ordinal);

    private static string? ChildKeyOf(JsonElement node)
    {
        if (!node.TryGetProperty("neuronUri", out var uri) || uri.ValueKind != JsonValueKind.String || uri.GetString() is not { } raw)
        {
            return null;
        }
        var slash = raw.LastIndexOf('/');
        return slash >= 0 && slash < raw.Length - 1 ? raw[(slash + 1)..] : null;
    }

    // A tab item or select option has no "kind" (only base-typed slots write the discriminator), nor has a card's child button: an action member marks the object.
    private static bool CarriesAction(JsonElement element)
        => Has(element, "command", JsonValueKind.Object) || Has(element, "close", JsonValueKind.Object) || Has(element, "intent", JsonValueKind.Object) || Has(element, "resolve", JsonValueKind.Object) || Has(element, "onSubmit", JsonValueKind.Object);

    private static bool Has(JsonElement element, string name, JsonValueKind kind) => element.TryGetProperty(name, out var value) && value.ValueKind == kind;

    // The node's command (an info bar's is its "close", a field's is its "onSubmit", and a kindless part's, such as a chat composer
    // or model picker, its "command" or else its "onSubmit"): target and signal are strings, args optional; null when it has none.
    public static DigitalBrain.UI.Command? CommandOf(JsonElement node)
    {
        var kindStr = node.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String ? kind.GetString() : null;
        if (kindStr == "neuronRef" && ChildKeyOf(node) is { } childKey)
        {
            var neuronType = node.TryGetProperty("neuronType", out var nt) && nt.ValueKind == JsonValueKind.String ? nt.GetString() : null;
            return neuronType switch
            {
                "control.button" => new DigitalBrain.UI.Command(childKey, "control.click"),
                "control.searchBox" => new DigitalBrain.UI.Command(childKey, "control.search"),
                _ => null,
            };
        }
        var member = kindStr is not null
            ? kindStr switch { "infoBar" => "close", "field" => "onSubmit", _ => "command" }
            : Has(node, "command", JsonValueKind.Object) ? "command" : "onSubmit";
        if (!node.TryGetProperty(member, out var command) || command.ValueKind != JsonValueKind.Object) { return null; }
        if (!command.TryGetProperty("target", out var target) || target.ValueKind != JsonValueKind.String
            || !command.TryGetProperty("signal", out var signal) || signal.ValueKind != JsonValueKind.String) { return null; }
        JsonElement? args = command.TryGetProperty("args", out var a) && a.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? a : null;
        return new DigitalBrain.UI.Command(target.GetString()!, signal.GetString()!, args);
    }

    // The member of a payload the host reserves for who activated the node; an author can never set it.
    public const string By = "by";

    private static bool HasBy(JsonElement element)
        => element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Any(p => string.Equals(p.Name, By, StringComparison.OrdinalIgnoreCase));

    // The command's args (a JSON object, or none) with the field value added as "value" and the host-asserted activator as "by";
    // without one, an author-declared "by" is removed.
    public static JsonElement Payload(JsonElement? args, string? fieldValue, string? by)
    {
        if (fieldValue is null && by is null && args is { } only && !HasBy(only)) { return only.Clone(); }
        var payload = args is { ValueKind: JsonValueKind.Object } given ? JsonObject.Create(given) ?? [] : [];
        if (fieldValue is not null) { payload["value"] = fieldValue; }
        List<string>? byKeys = null;
        foreach (var (key, _) in payload)
        {
            if (string.Equals(key, By, StringComparison.OrdinalIgnoreCase))
            {
                byKeys ??= [];
                byKeys.Add(key);
            }
        }
        if (byKeys is not null)
        {
            foreach (var key in byKeys) { payload.Remove(key); }
        }
        if (by is not null) { payload[By] = by; }
        using var doc = JsonDocument.Parse(payload.ToJsonString());
        return doc.RootElement.Clone();
    }

    // Whether any command (or field onSubmit) in the view declares the host-reserved "by" in its args.
    public static bool DeclaresBy(JsonElement root)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name is "command" or "close" or "onSubmit" && property.Value.ValueKind == JsonValueKind.Object
                        && property.Value.TryGetProperty("args", out var args) && HasBy(args)) { return true; }
                    pending.Push(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }

        return false;
    }
}
