using System.Text.Json.Nodes;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;

namespace IntoChat.Software.UI.Internal.Shell.Shared;

internal static class ChildKeys
{
    public static PublishedView? Hide(PublishedView? view) => view is null ? null : view with { View = Hide(view.View) };
    public static PublishedView? Screen(PublishedView? view) => view is null ? null : view with { View = Screen(view.View) };

    public static JsonElement Screen(JsonElement view)
    {
        var hidden = Hide(view);
        if (JsonNode.Parse(hidden.GetRawText()) is not JsonObject obj) { return hidden; }
        obj["acts"] = View.ActRoute;
        using var doc = JsonDocument.Parse(obj.ToJsonString());
        return doc.RootElement.Clone();
    }

    public static JsonElement Hide(JsonElement view)
    {
        var raw = view.GetRawText();
        if (!raw.Contains("\"" + NeuronRef.ChildKind + "\"", StringComparison.Ordinal) && !raw.Contains("\"acts\"", StringComparison.Ordinal))
        {
            return view;
        }
        var root = JsonNode.Parse(raw);
        if (root is null) { return view; }
        if (root is JsonObject top) { top.Remove("acts"); }
        Rewrite(root);
        using var doc = JsonDocument.Parse(root.ToJsonString());
        return doc.RootElement.Clone();
    }

    private static void Rewrite(JsonNode node)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array) { if (item is not null) { Rewrite(item); } }
                break;
            case JsonObject obj:
                if (IsChild(obj)) { obj["neuronUri"] = KeyOf((string?)obj["neuronUri"]); }
                foreach (var (_, value) in obj.ToArray()) { if (value is not null) { Rewrite(value); } }
                break;
        }
    }

    private static bool IsChild(JsonObject obj)
        => obj["kind"]?.GetValueKind() == JsonValueKind.String && (string?)obj["kind"] == "neuronRef"
            && obj["refKind"]?.GetValueKind() == JsonValueKind.String && (string?)obj["refKind"] == NeuronRef.ChildKind
            && obj["neuronUri"]?.GetValueKind() == JsonValueKind.String;

    private static string KeyOf(string? uri)
    {
        if (uri is null || !NeuronId.TryParse(uri, out var id)) { return ""; }
        if (id.Key.LastIndexOf('/') is var slash and > 0) { return id.Key[(slash + 1)..]; }
        return id.Type is "apps" or "units" ? uri : "";
    }
}
