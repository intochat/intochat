using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class FigCraftNodeMutations
{
    public static FigCraftCommandResult ApplySetLayout(JsonObject nodes, FigCraftCommand.SetLayout cmd)
    {
        var node = RequireNode(nodes, cmd.NodeId);
        var prms = cmd.Params;
        if ((FigCraftArchiveIo.GetString(prms, "direction") ?? FigCraftArchiveIo.GetString(prms, "layoutMode")) is { Length: > 0 } dir)
        {
            node["layoutMode"] = dir.Trim().ToLowerInvariant() switch { "horizontal" or "row" => "HORIZONTAL", "vertical" or "column" => "VERTICAL", "none" => "NONE", _ => dir.Trim().ToUpperInvariant() };
        }
        if ((FigCraftArchiveIo.GetDouble(prms, "gap") ?? FigCraftArchiveIo.GetDouble(prms, "itemSpacing")) is { } gap) { node["itemSpacing"] = gap; }
        ApplyPaddingAndAlignment(node, prms);
        return new($"Updated auto-layout on node {cmd.NodeId}.");
    }

    public static FigCraftCommandResult ApplySetStyle(JsonObject nodes, FigCraftCommand.SetStyle cmd)
    {
        var node = RequireNode(nodes, cmd.NodeId);
        var prms = cmd.Params;
        if ((FigCraftArchiveIo.GetString(prms, "fill") ?? FigCraftArchiveIo.GetString(prms, "fillColor")) is { Length: > 0 } fillHex)
        {
            node["fills"] = SolidPaint(ParseHexColor(fillHex), withBlend: true);
        }
        if ((FigCraftArchiveIo.GetString(prms, "fillToken") ?? FigCraftArchiveIo.GetString(prms, "fillStyleId")) is { Length: > 0 } fillToken)
        {
            node["fillStyleId"] = fillToken;
            SetBoundVariable(node, "fills", fillToken);
        }
        if ((FigCraftArchiveIo.GetString(prms, "stroke") ?? FigCraftArchiveIo.GetString(prms, "strokeColor")) is { Length: > 0 } strokeHex)
        {
            node["strokes"] = SolidPaint(ParseHexColor(strokeHex), withBlend: false);
        }
        ApplyStrokeAndTypography(node, prms);
        return new($"Updated style on node {cmd.NodeId}.");
    }

    public static FigCraftCommandResult ApplyInstantiate(JsonObject docObj, JsonObject nodes, FigCraftCommand.InstantiateComponent cmd)
    {
        var prms = cmd.Params;
        var pages = docObj["pages"] as JsonArray;
        var parentId = FigCraftArchiveIo.GetInt(prms, "parentId") ?? FigCraftArchiveIo.GetInt(prms, "pageId") ?? (pages is { Count: > 0 } ? (pages[0]?.GetValue<int>() ?? 1) : 1);
        var parentNode = RequireNode(nodes, parentId);
        var (compId, compName, sourceComp) = ResolveComponentSource(nodes, prms);
        var nextId = AllocateNextId(docObj, nodes);
        var resolvedCompName = sourceComp?["name"]?.GetValue<string>() ?? compName ?? $"Component {compId}";
        var instanceName = FigCraftArchiveIo.GetString(prms, "name") ?? resolvedCompName;
        var instance = BuildInstanceNode(nextId, parentId, compId, resolvedCompName, instanceName, sourceComp, prms);
        nodes[nextId.ToString(CultureInfo.InvariantCulture)] = instance;
        AppendChildId(parentNode, nextId);
        return new($"Instantiated component '{resolvedCompName}' as '{instanceName}' (id={nextId}) under parent {parentId}.", nextId);
    }

    public static FigCraftCommandResult ApplySetVariable(JsonObject docObj, FigCraftCommand.SetVariable cmd)
    {
        var variablesObj = docObj["variables"] as JsonObject ?? new JsonObject();
        docObj["variables"] = variablesObj;
        JsonNode? parsedValue = cmd.Params.ValueKind == JsonValueKind.Object && cmd.Params.TryGetProperty("value", out var valEl) ? JsonNode.Parse(valEl.GetRawText()) : null;
        var collection = FigCraftArchiveIo.GetString(cmd.Params, "collection");
        var varType = FigCraftArchiveIo.GetString(cmd.Params, "type");
        var mode = FigCraftArchiveIo.GetString(cmd.Params, "mode");
        if (!string.IsNullOrWhiteSpace(collection) || !string.IsNullOrWhiteSpace(varType) || !string.IsNullOrWhiteSpace(mode))
        {
            var entry = variablesObj[cmd.Name] as JsonObject ?? new JsonObject();
            entry["value"] = parsedValue;
            if (!string.IsNullOrWhiteSpace(collection)) { entry["collection"] = collection; }
            if (!string.IsNullOrWhiteSpace(varType)) { entry["type"] = varType; }
            if (!string.IsNullOrWhiteSpace(mode)) { entry["mode"] = mode; }
            variablesObj[cmd.Name] = entry;
        }
        else
        {
            variablesObj[cmd.Name] = parsedValue;
        }
        return new($"Set variable '{cmd.Name}' in '{cmd.OutputFileName}'.");
    }

    public static JsonObject RequireNode(JsonObject nodes, int id)
        => nodes[id.ToString(CultureInfo.InvariantCulture)] as JsonObject ?? throw new KeyNotFoundException($"Node {id} does not exist in document.");

    public static int AllocateNextId(JsonObject docObj, JsonObject nodesObj)
    {
        var nextId = docObj["next_id"]?.GetValue<int>() ?? (nodesObj.Count + 10);
        while (nodesObj.ContainsKey(nextId.ToString(CultureInfo.InvariantCulture))) { nextId++; }
        docObj["next_id"] = nextId + 1;
        return nextId;
    }

    public static void AppendChildId(JsonObject parentNode, int childId)
    {
        var childrenArr = parentNode["children"] as JsonArray ?? [];
        childrenArr.Add((JsonNode)JsonValue.Create(childId));
        parentNode["children"] = childrenArr;
    }

    public static int CloneSubtree(JsonObject docObj, JsonObject nodesObj, int sourceId, int newParentId)
    {
        var sourceNode = RequireNode(nodesObj, sourceId);
        var newId = AllocateNextId(docObj, nodesObj);
        var cloned = (JsonObject)sourceNode.DeepClone();
        cloned["id"] = newId;
        cloned["parent"] = newParentId;
        var newChildren = new JsonArray();
        if (sourceNode["children"] is JsonArray sourceChildren)
        {
            foreach (var ch in sourceChildren)
            {
                if (ch is null) { continue; }
                var childId = ch.GetValue<int>();
                if (nodesObj.ContainsKey(childId.ToString(CultureInfo.InvariantCulture)))
                {
                    newChildren.Add((JsonNode)JsonValue.Create(CloneSubtree(docObj, nodesObj, childId, newId)));
                }
            }
        }
        cloned["children"] = newChildren;
        nodesObj[newId.ToString(CultureInfo.InvariantCulture)] = cloned;
        return newId;
    }

    private static void ApplyPaddingAndAlignment(JsonObject node, JsonElement prms)
    {
        var uniformPadding = FigCraftArchiveIo.GetDouble(prms, "padding");
        if ((FigCraftArchiveIo.GetDouble(prms, "paddingTop") ?? uniformPadding) is { } pt) { node["paddingTop"] = pt; }
        if ((FigCraftArchiveIo.GetDouble(prms, "paddingRight") ?? uniformPadding) is { } pr) { node["paddingRight"] = pr; }
        if ((FigCraftArchiveIo.GetDouble(prms, "paddingBottom") ?? uniformPadding) is { } pb) { node["paddingBottom"] = pb; }
        if ((FigCraftArchiveIo.GetDouble(prms, "paddingLeft") ?? uniformPadding) is { } pl) { node["paddingLeft"] = pl; }
        if ((FigCraftArchiveIo.GetString(prms, "primaryAxisAlignItems") ?? FigCraftArchiveIo.GetString(prms, "mainAlign")) is { Length: > 0 } main) { node["primaryAxisAlignItems"] = main.Trim().ToUpperInvariant(); }
        if ((FigCraftArchiveIo.GetString(prms, "counterAxisAlignItems") ?? FigCraftArchiveIo.GetString(prms, "crossAlign")) is { Length: > 0 } cross) { node["counterAxisAlignItems"] = cross.Trim().ToUpperInvariant(); }
        if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("wrap", out var wrapEl) && wrapEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            node["layoutWrap"] = wrapEl.GetBoolean() ? "WRAP" : "NO_WRAP";
        }
    }

    private static void ApplyStrokeAndTypography(JsonObject node, JsonElement prms)
    {
        if (FigCraftArchiveIo.GetDouble(prms, "strokeWeight") is { } sw) { node["strokeWeight"] = sw; }
        if ((FigCraftArchiveIo.GetString(prms, "strokeToken") ?? FigCraftArchiveIo.GetString(prms, "strokeStyleId")) is { Length: > 0 } strokeToken)
        {
            node["strokeStyleId"] = strokeToken;
            SetBoundVariable(node, "strokes", strokeToken);
        }
        if ((FigCraftArchiveIo.GetDouble(prms, "cornerRadius") ?? FigCraftArchiveIo.GetDouble(prms, "radius")) is { } radius) { node["cornerRadius"] = radius; }
        if (FigCraftArchiveIo.GetDouble(prms, "opacity") is { } opacity) { node["opacity"] = Math.Clamp(opacity, 0.0, 1.0); }
        if ((FigCraftArchiveIo.GetString(prms, "textStyleId") ?? FigCraftArchiveIo.GetString(prms, "typographyToken")) is { Length: > 0 } textStyle)
        {
            node["textStyleId"] = textStyle;
            SetBoundVariable(node, "typography", textStyle);
        }
        if (FigCraftArchiveIo.GetDouble(prms, "fontSize") is { } fontSize) { node["fontSize"] = fontSize; }
        if (FigCraftArchiveIo.GetString(prms, "fontFamily") is { Length: > 0 } fontFamily) { node["fontFamily"] = fontFamily; }
        if (FigCraftArchiveIo.GetInt(prms, "fontWeight") is { } fontWeight) { node["fontWeight"] = fontWeight; }
    }

    private static (int? CompId, string? CompName, JsonObject? Source) ResolveComponentSource(JsonObject nodes, JsonElement prms)
    {
        var compId = FigCraftArchiveIo.GetInt(prms, "componentId");
        var compName = FigCraftArchiveIo.GetString(prms, "componentName") ?? FigCraftArchiveIo.GetString(prms, "component");
        JsonObject? sourceComp = null;
        if (compId is { } cid && nodes[cid.ToString(CultureInfo.InvariantCulture)] is JsonObject foundById) { sourceComp = foundById; }
        else if (!string.IsNullOrWhiteSpace(compName))
        {
            foreach (var (_, nv) in nodes)
            {
                if (nv is JsonObject candidate && candidate["type"]?.GetValue<string>() is "component" or "componentSet"
                    && string.Equals(candidate["name"]?.GetValue<string>(), compName, StringComparison.OrdinalIgnoreCase))
                {
                    sourceComp = candidate;
                    compId = candidate["id"]?.GetValue<int>();
                    break;
                }
            }
        }
        if (sourceComp is null && string.IsNullOrWhiteSpace(compName) && compId is null)
        {
            throw new ArgumentException("component.instantiate requires componentId or componentName.");
        }
        return (compId, compName, sourceComp);
    }

    private static JsonObject BuildInstanceNode(int nextId, int parentId, int? compId, string resolvedCompName, string instanceName, JsonObject? sourceComp, JsonElement prms)
    {
        var instance = new JsonObject
        {
            ["id"] = nextId,
            ["name"] = instanceName,
            ["type"] = "instance",
            ["parent"] = parentId,
            ["componentId"] = compId,
            ["componentName"] = resolvedCompName,
            ["children"] = new JsonArray(),
            ["width"] = FigCraftArchiveIo.GetDouble(prms, "width") ?? sourceComp?["width"]?.GetValue<double>() ?? 200.0,
            ["height"] = FigCraftArchiveIo.GetDouble(prms, "height") ?? sourceComp?["height"]?.GetValue<double>() ?? 40.0,
        };
        if (FigCraftArchiveIo.GetDouble(prms, "x") is { } ix) { instance["x"] = ix; }
        if (FigCraftArchiveIo.GetDouble(prms, "y") is { } iy) { instance["y"] = iy; }
        if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("overrides", out var ovEl) && ovEl.ValueKind == JsonValueKind.Object) { instance["overrides"] = JsonNode.Parse(ovEl.GetRawText()); }
        return instance;
    }

    private static JsonArray SolidPaint(JsonObject colorObj, bool withBlend)
    {
        var paint = new JsonObject { ["type"] = "solid", ["color"] = colorObj, ["opacity"] = 1.0, ["visible"] = true };
        if (withBlend) { paint["blend"] = "normal"; }
        return new JsonArray((JsonNode)paint);
    }

    private static void SetBoundVariable(JsonObject node, string slot, string tokenName)
    {
        var bound = node["boundVariables"] as JsonObject ?? new JsonObject();
        bound[slot] = tokenName;
        node["boundVariables"] = bound;
    }

    private static JsonObject ParseHexColor(string hex)
    {
        var raw = hex.Trim().TrimStart('#');
        if (raw.Length is 6 or 8
            && int.TryParse(raw[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            && int.TryParse(raw[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            && int.TryParse(raw[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            var a = raw.Length == 8 && int.TryParse(raw[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var av) ? av / 255.0 : 1.0;
            return new JsonObject { ["r"] = Math.Round(r / 255.0, 4), ["g"] = Math.Round(g / 255.0, 4), ["b"] = Math.Round(b / 255.0, 4), ["a"] = Math.Round(a, 4) };
        }
        throw new ArgumentException($"Invalid hex color '{hex}'. Expected #RRGGBB or #RRGGBBAA.");
    }
}
