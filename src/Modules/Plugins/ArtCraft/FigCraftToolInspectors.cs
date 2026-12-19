using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class FigCraftToolInspectors
{
    public static JsonArray CollectComponents(JsonObject? nodesObj)
    {
        var components = new JsonArray();
        if (nodesObj is null) { return components; }
        foreach (var (_, nodeVal) in nodesObj)
        {
            if (nodeVal is not JsonObject n) { continue; }
            var t = n["type"]?.GetValue<string>();
            if (t is not ("component" or "componentSet")) { continue; }
            components.Add((JsonNode)new JsonObject { ["id"] = n["id"]?.DeepClone(), ["type"] = t, ["name"] = n["name"]?.GetValue<string>() ?? "", ["width"] = n["width"]?.DeepClone(), ["height"] = n["height"]?.DeepClone() });
        }
        return components;
    }

    public static JsonArray CollectStyles(JsonArray? styles)
    {
        var arr = new JsonArray();
        if (styles is null) { return arr; }
        foreach (var s in styles)
        {
            if (s is JsonObject so) { arr.Add((JsonNode)new JsonObject { ["id"] = so["id"]?.GetValue<string>(), ["name"] = so["name"]?.GetValue<string>(), ["type"] = so["type"]?.GetValue<string>() }); }
        }
        return arr;
    }

    public static JsonArray CollectCollections(JsonObject docObj)
    {
        var collectionsArr = new JsonArray();
        if (docObj["variables"] is JsonObject vars && vars["collections"] is JsonArray cols)
        {
            foreach (var col in cols) { if (col is JsonObject co) { collectionsArr.Add(co.DeepClone()); } }
        }
        return collectionsArr;
    }

    public static JsonArray CollectSearchHits(JsonObject? nodesObj, string query, string? typeFilter, int limit)
    {
        var hits = new JsonArray();
        if (nodesObj is null) { return hits; }
        foreach (var (_, nodeVal) in nodesObj)
        {
            if (nodeVal is not JsonObject n || !MatchesSearch(n, query, typeFilter)) { continue; }
            hits.Add((JsonNode)new JsonObject
            {
                ["id"] = n["id"]?.DeepClone(),
                ["type"] = n["type"]?.GetValue<string>() ?? "",
                ["name"] = n["name"]?.GetValue<string>() ?? "",
                ["characters"] = n["characters"]?.GetValue<string>(),
                ["parent"] = n["parent"]?.DeepClone(),
            });
            if (hits.Count >= limit) { break; }
        }
        return hits;
    }

    private static bool MatchesSearch(JsonObject n, string query, string? typeFilter)
    {
        var type = n["type"]?.GetValue<string>() ?? "";
        var name = n["name"]?.GetValue<string>() ?? "";
        var chars = n["characters"]?.GetValue<string>() ?? "";
        if (!string.IsNullOrWhiteSpace(typeFilter) && !string.Equals(type, typeFilter.Trim(), StringComparison.OrdinalIgnoreCase)) { return false; }
        return string.IsNullOrWhiteSpace(query) || name.Contains(query, StringComparison.OrdinalIgnoreCase) || chars.Contains(query, StringComparison.OrdinalIgnoreCase) || type.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public static JsonArray CollectChildSummaries(JsonObject node, JsonObject nodesObj)
    {
        var childSummaries = new JsonArray();
        if (node["children"] is not JsonArray chIds) { return childSummaries; }
        foreach (var cidEl in chIds)
        {
            if (nodesObj[cidEl?.ToString() ?? ""] is JsonObject cn)
            {
                childSummaries.Add((JsonNode)new JsonObject { ["id"] = cn["id"]?.DeepClone(), ["type"] = cn["type"]?.GetValue<string>(), ["name"] = cn["name"]?.GetValue<string>(), ["characters"] = cn["characters"]?.GetValue<string>() });
            }
        }
        return childSummaries;
    }

    public static JsonArray LoadConnectLinks(string connectPath, string? filter)
    {
        var linksOut = new JsonArray();
        if (!File.Exists(connectPath)) { return linksOut; }
        using var doc = JsonDocument.Parse(File.ReadAllText(connectPath, Encoding.UTF8));
        if (!doc.RootElement.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array) { return linksOut; }
        foreach (var link in links.EnumerateArray())
        {
            var comp = FigCraftArchiveIo.GetString(link, "component") ?? "";
            var name = FigCraftArchiveIo.GetString(link, "name") ?? "";
            var tmpl = FigCraftArchiveIo.GetString(link, "template") ?? "";
            if (!string.IsNullOrWhiteSpace(filter) && !comp.Contains(filter, StringComparison.OrdinalIgnoreCase) && !name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !tmpl.Contains(filter, StringComparison.OrdinalIgnoreCase)) { continue; }
            linksOut.Add(JsonNode.Parse(link.GetRawText()));
        }
        return linksOut;
    }

    public static JsonArray StandingLaws() => new(
        (JsonNode)"Inter / Inter Display only across all UI surfaces; never monospace in user-facing UI.",
        (JsonNode)"Use .Tabular() / font-variant-numeric: tabular-nums for numbers, metrics, latencies, keys, and timestamps.",
        (JsonNode)"Use InlineSaveField / UiInlineSave (idle -> dirty -> saving -> saved) for single-field edit+save instead of separate TextBox + Save button rows.",
        (JsonNode)"Use StatusChip / UiStatusChip with icon + word (never color-only dots).",
        (JsonNode)"One PrimaryButton per surface; SoftButton for secondary tinted actions; DangerPrimaryButton only inside destructive confirmation dialogs.");
}
