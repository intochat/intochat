using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

internal abstract record FigCraftCommand
{
    internal sealed record RenameNode(int NodeId, string Name) : FigCraftCommand;
    internal sealed record SetText(int NodeId, string Characters, string? Name) : FigCraftCommand;
    internal sealed record ResizeNode(int NodeId, double? Width, double? Height) : FigCraftCommand;
    internal sealed record CreateFrame(int ParentId, string? Name, double Width, double Height) : FigCraftCommand;
    internal sealed record CloneFrame(int SourceId, int? TargetParentId, string? Name, double OffsetX, double OffsetY) : FigCraftCommand;
    internal sealed record SetLayout(int NodeId, JsonElement Params) : FigCraftCommand;
    internal sealed record SetStyle(int NodeId, JsonElement Params) : FigCraftCommand;
    internal sealed record InstantiateComponent(JsonElement Params) : FigCraftCommand;
    internal sealed record SetVariable(string Name, JsonElement Params, string OutputFileName) : FigCraftCommand;
    internal sealed record GenericStamp(string CommandName, string OutputFileName) : FigCraftCommand;
}

internal readonly record struct FigCraftCommandResult(string SummaryMessage, int? CreatedNodeId = null);

internal static class FigCraftSceneMutator
{
    private static readonly FrozenDictionary<string, Func<JsonObject, JsonObject, JsonElement, string, TimeProvider, FigCraftCommandResult>> Dispatch =
        new Dictionary<string, Func<JsonObject, JsonObject, JsonElement, string, TimeProvider, FigCraftCommandResult>>(StringComparer.OrdinalIgnoreCase)
        {
            ["node.rename"] = static (_, nodes, prms, _, _) => ApplyRename(nodes, ParseRename(prms)),
            ["text.set"] = static (_, nodes, prms, _, _) => ApplySetText(nodes, ParseSetText(prms)),
            ["node.resize"] = static (_, nodes, prms, _, _) => ApplyResize(nodes, ParseResize(prms)),
            ["frame.create"] = static (doc, nodes, prms, _, _) => ApplyCreateFrame(doc, nodes, ParseCreateFrame(doc, prms)),
            ["node.create_frame"] = static (doc, nodes, prms, _, _) => ApplyCreateFrame(doc, nodes, ParseCreateFrame(doc, prms)),
            ["frame.clone"] = static (doc, nodes, prms, _, _) => ApplyCloneFrame(doc, nodes, ParseCloneFrame(prms)),
            ["layout.set"] = static (_, nodes, prms, _, _) => FigCraftNodeMutations.ApplySetLayout(nodes, new FigCraftCommand.SetLayout(RequireNodeId(prms, "layout.set"), prms)),
            ["style.set"] = static (_, nodes, prms, _, _) => FigCraftNodeMutations.ApplySetStyle(nodes, new FigCraftCommand.SetStyle(RequireNodeId(prms, "style.set"), prms)),
            ["component.instantiate"] = static (doc, nodes, prms, _, _) => FigCraftNodeMutations.ApplyInstantiate(doc, nodes, new FigCraftCommand.InstantiateComponent(prms)),
            ["variable.set"] = static (doc, _, prms, outputFile, _) => FigCraftNodeMutations.ApplySetVariable(doc, new FigCraftCommand.SetVariable(RequireVariableName(prms), prms, outputFile)),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static ToolResult RunCommand(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args,
        TimeProvider clock)
    {
        var command = (FigCraftArchiveIo.GetString(args, "command") ?? FigCraftArchiveIo.GetString(args, "id") ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(command)) { return new ToolResult(true, "Parameter 'command' is required.", []); }
        var inputPhysical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "path"));
        var outputRaw = FigCraftArchiveIo.GetString(args, "outputPath");
        var outputPhysical = string.IsNullOrWhiteSpace(outputRaw) ? inputPhysical : FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, outputRaw, allowNonExistent: true);
        var (docObj, _) = FigCraftArchiveIo.LoadDocumentJson(inputPhysical);
        var thumbBytes = FigCraftArchiveIo.TryReadThumbnailBytes(inputPhysical);
        var nodesObj = docObj["nodes"] as JsonObject ?? new JsonObject();
        docObj["nodes"] = nodesObj;
        var prms = args.TryGetProperty("params", out var pEl) && pEl.ValueKind == JsonValueKind.Object ? pEl : args;
        var outcome = Dispatch.TryGetValue(command, out var handler)
            ? handler(docObj, nodesObj, prms, Path.GetFileName(outputPhysical), clock)
            : ApplyStamp(docObj, new FigCraftCommand.GenericStamp(command, Path.GetFileName(outputPhysical)), clock);
        FigCraftArchiveIo.SaveFigCraftArchive(outputPhysical, docObj, thumbBytes);
        var res = new JsonObject { ["ok"] = true, ["command"] = command, ["outputPath"] = outputPhysical, ["summary"] = outcome.SummaryMessage };
        if (outcome.CreatedNodeId is { } cidOut) { res["nodeId"] = cidOut; }
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(res), []);
    }

    private static int RequireNodeId(JsonElement prms, string op)
        => FigCraftArchiveIo.GetInt(prms, "nodeId") ?? FigCraftArchiveIo.GetInt(prms, "id") ?? throw new ArgumentException($"{op} requires nodeId.");

    private static string RequireVariableName(JsonElement prms)
        => FigCraftArchiveIo.GetString(prms, "name") ?? FigCraftArchiveIo.GetString(prms, "key") ?? throw new ArgumentException("variable.set requires 'name' or 'key'.");

    private static FigCraftCommand.RenameNode ParseRename(JsonElement prms)
        => new(RequireNodeId(prms, "node.rename"), FigCraftArchiveIo.GetString(prms, "name") ?? throw new ArgumentException("node.rename requires name."));

    private static FigCraftCommand.SetText ParseSetText(JsonElement prms)
        => new(RequireNodeId(prms, "text.set"), FigCraftArchiveIo.GetString(prms, "characters") ?? FigCraftArchiveIo.GetString(prms, "text") ?? throw new ArgumentException("text.set requires characters."), FigCraftArchiveIo.GetString(prms, "name"));

    private static FigCraftCommand.ResizeNode ParseResize(JsonElement prms)
        => new(RequireNodeId(prms, "node.resize"), FigCraftArchiveIo.GetDouble(prms, "width"), FigCraftArchiveIo.GetDouble(prms, "height"));

    private static FigCraftCommand.CreateFrame ParseCreateFrame(JsonObject docObj, JsonElement prms)
    {
        var pages = docObj["pages"] as JsonArray;
        var defaultParent = pages is { Count: > 0 } ? (pages[0]?.GetValue<int>() ?? 1) : 1;
        var parentId = FigCraftArchiveIo.GetInt(prms, "parentId") ?? FigCraftArchiveIo.GetInt(prms, "pageId") ?? defaultParent;
        return new(parentId, FigCraftArchiveIo.GetString(prms, "name"), FigCraftArchiveIo.GetDouble(prms, "width") ?? 720.0, FigCraftArchiveIo.GetDouble(prms, "height") ?? 480.0);
    }

    private static FigCraftCommand.CloneFrame ParseCloneFrame(JsonElement prms)
    {
        var sourceId = FigCraftArchiveIo.GetInt(prms, "nodeId") ?? FigCraftArchiveIo.GetInt(prms, "sourceNodeId") ?? FigCraftArchiveIo.GetInt(prms, "id")
            ?? throw new ArgumentException("frame.clone requires nodeId.");
        var parentId = FigCraftArchiveIo.GetInt(prms, "parentId") ?? FigCraftArchiveIo.GetInt(prms, "pageId");
        return new(sourceId, parentId, FigCraftArchiveIo.GetString(prms, "name"), FigCraftArchiveIo.GetDouble(prms, "offsetX") ?? 40.0, FigCraftArchiveIo.GetDouble(prms, "offsetY") ?? 0.0);
    }

    private static FigCraftCommandResult ApplyRename(JsonObject nodes, FigCraftCommand.RenameNode cmd)
    {
        FigCraftNodeMutations.RequireNode(nodes, cmd.NodeId)["name"] = cmd.Name;
        return new($"Renamed node {cmd.NodeId} to '{cmd.Name}'.");
    }

    private static FigCraftCommandResult ApplySetText(JsonObject nodes, FigCraftCommand.SetText cmd)
    {
        var node = FigCraftNodeMutations.RequireNode(nodes, cmd.NodeId);
        node["characters"] = cmd.Characters;
        if (cmd.Name is { Length: > 0 } nm) { node["name"] = nm; }
        return new($"Updated text on node {cmd.NodeId} ({cmd.Characters.Length} chars).");
    }

    private static FigCraftCommandResult ApplyResize(JsonObject nodes, FigCraftCommand.ResizeNode cmd)
    {
        var node = FigCraftNodeMutations.RequireNode(nodes, cmd.NodeId);
        if (cmd.Width is { } w) { node["width"] = w; }
        if (cmd.Height is { } h) { node["height"] = h; }
        return new($"Resized node {cmd.NodeId}.");
    }

    private static FigCraftCommandResult ApplyCreateFrame(JsonObject docObj, JsonObject nodes, FigCraftCommand.CreateFrame cmd)
    {
        var nextId = FigCraftNodeMutations.AllocateNextId(docObj, nodes);
        var parentNode = FigCraftNodeMutations.RequireNode(nodes, cmd.ParentId);
        var frameName = cmd.Name ?? $"Frame {nextId}";
        var newFrame = new JsonObject
        {
            ["id"] = nextId,
            ["name"] = frameName,
            ["type"] = "frame",
            ["parent"] = cmd.ParentId,
            ["children"] = new JsonArray(),
            ["width"] = cmd.Width,
            ["height"] = cmd.Height,
            ["fills"] = new JsonArray((JsonNode)new JsonObject { ["type"] = "solid", ["color"] = new JsonObject { ["r"] = 0.086, ["g"] = 0.11, ["b"] = 0.165, ["a"] = 1.0 }, ["opacity"] = 1.0, ["visible"] = true, ["blend"] = "normal" }),
        };
        nodes[nextId.ToString(CultureInfo.InvariantCulture)] = newFrame;
        FigCraftNodeMutations.AppendChildId(parentNode, nextId);
        return new($"Created frame '{frameName}' (id={nextId}, {cmd.Width}x{cmd.Height}) under parent {cmd.ParentId}.", nextId);
    }

    private static FigCraftCommandResult ApplyCloneFrame(JsonObject docObj, JsonObject nodes, FigCraftCommand.CloneFrame cmd)
    {
        var sourceNode = FigCraftNodeMutations.RequireNode(nodes, cmd.SourceId);
        var defaultParentId = sourceNode["parent"]?.GetValue<int>() ?? (docObj["pages"] is JsonArray { Count: > 0 } pgs ? pgs[0]?.GetValue<int>() ?? 1 : 1);
        var targetParentId = cmd.TargetParentId ?? defaultParentId;
        var targetParent = FigCraftNodeMutations.RequireNode(nodes, targetParentId);
        var clonedRootId = FigCraftNodeMutations.CloneSubtree(docObj, nodes, cmd.SourceId, targetParentId);
        var clonedRoot = FigCraftNodeMutations.RequireNode(nodes, clonedRootId);
        var cloneName = cmd.Name ?? $"{sourceNode["name"]?.GetValue<string>() ?? "Frame"} Copy";
        clonedRoot["name"] = cloneName;
        if (clonedRoot["x"] is not null || cmd.OffsetX != 0.0) { clonedRoot["x"] = (clonedRoot["x"]?.GetValue<double>() ?? 0.0) + cmd.OffsetX; }
        if (clonedRoot["y"] is not null || cmd.OffsetY != 0.0) { clonedRoot["y"] = (clonedRoot["y"]?.GetValue<double>() ?? 0.0) + cmd.OffsetY; }
        FigCraftNodeMutations.AppendChildId(targetParent, clonedRootId);
        return new($"Cloned node {cmd.SourceId} to '{cloneName}' (id={clonedRootId}) under parent {targetParentId}.", clonedRootId);
    }

    private static FigCraftCommandResult ApplyStamp(JsonObject docObj, FigCraftCommand.GenericStamp cmd, TimeProvider clock)
    {
        var comments = docObj["comments"] as JsonArray ?? [];
        comments.Add((JsonNode)new JsonObject { ["command"] = cmd.CommandName, ["appliedAtUtc"] = clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture) });
        docObj["comments"] = comments;
        return new($"Recorded FigCraft command '{cmd.CommandName}' on '{cmd.OutputFileName}'.");
    }
}
