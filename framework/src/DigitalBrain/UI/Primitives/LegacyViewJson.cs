using System.Text.Json;
using System.Text.Json.Nodes;

namespace DigitalBrain.UI;

public static class LegacyViewJson
{
    private const string LegacyChildKind = "slot";

    public static JsonElement Normalize(JsonElement view)
    {
        if (view.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)) { return view; }
        var raw = view.GetRawText();
        if (!raw.Contains("\"emit\"", StringComparison.Ordinal) && !raw.Contains("\"owner\"", StringComparison.Ordinal)
            && !raw.Contains("\"" + LegacyChildKind + "\"", StringComparison.Ordinal)) { return view; }
        var root = JsonNode.Parse(raw);
        if (root is null || !Rewrite(root)) { return view; }
        using var normalized = JsonDocument.Parse(root.ToJsonString());
        return normalized.RootElement.Clone();
    }

    private static bool Rewrite(JsonNode node)
    {
        var changed = false;
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array) { if (item is not null) { changed |= Rewrite(item); } }
                break;
            case JsonObject obj:
                changed = RewriteObject(obj);
                break;
        }
        return changed;
    }

    private static bool RewriteObject(JsonObject obj)
    {
        var changed = false;
        if (obj["kind"] is JsonValue kind && kind.GetValueKind() == JsonValueKind.String && kind.GetValue<string>() == "neuronRef"
            && obj["refKind"] is JsonValue refKind && refKind.GetValueKind() == JsonValueKind.String && refKind.GetValue<string>() == LegacyChildKind)
        {
            obj["refKind"] = NeuronRef.ChildKind;
            changed = true;
        }
        if (obj.ContainsKey("emit"))
        {
            if (obj["emit"] is JsonObject emit && CommandOf(emit) is { } command && obj["command"] is null) { obj["command"] = command; }
            _ = obj.Remove("emit");
            changed = true;
        }
        if (obj["onSubmit"] is JsonObject submit && submit["target"] is null && CommandOf(submit) is { } submitted)
        {
            obj["onSubmit"] = submitted;
            changed = true;
        }
        foreach (var (name, value) in obj.ToArray())
        {
            if (value is not null && name is not ("args" or "props")) { changed |= Rewrite(value); }
        }
        return changed;
    }

    private static JsonObject? CommandOf(JsonObject emit)
    {
        if (emit["signal"] is not JsonValue signal || signal.GetValueKind() != JsonValueKind.String) { return null; }
        var command = new JsonObject { ["target"] = ".", ["signal"] = signal.GetValue<string>() };
        if (emit["args"] is { } args && args.GetValueKind() != JsonValueKind.Null) { command["args"] = args.DeepClone(); }
        return command;
    }
}
