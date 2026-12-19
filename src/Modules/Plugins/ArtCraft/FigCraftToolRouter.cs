using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class FigCraftToolRouter
{
    public static ToolResult OpenFile(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var physical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "path"));
        var (docObj, hasThumb) = FigCraftArchiveIo.LoadDocumentJson(physical);
        var fileName = Path.GetFileName(physical);
        var stagedPath = Path.Combine(FigCraftPathResolver.ResolveLocalStagingRoot(brain, workspaceMountRoot), "design", fileName);
        CopyIfDifferent(physical, stagedPath);
        var storedPath = $"/work/design/{fileName}";
        var physicalDir = Path.GetDirectoryName(physical);
        var companionDir = Directory.Exists(physicalDir) && File.Exists(Path.Combine(physicalDir!, "figcraft.connect.json"))
            ? physicalDir
            : FigCraftPathResolver.ResolveDefaultDesignDirectory();
        openByBrain[brain.Value] = new ActiveFigCraftDocument(physical, storedPath, companionDir);
        var summary = new JsonObject
        {
            ["doc"] = 1,
            ["name"] = docObj["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(fileName),
            ["physicalPath"] = physical,
            ["storedWorkspacePath"] = storedPath,
            ["studioWebUrl"] = $"/artcraft/figcraft/?doc={Uri.EscapeDataString(storedPath)}",
            ["nodeCount"] = (docObj["nodes"] as JsonObject)?.Count ?? 0,
            ["hasEmbeddedThumbnail"] = hasThumb,
            ["pages"] = FigCraftArchiveIo.ExtractPageSummaries(docObj),
        };
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(summary), []);
    }

    public static ToolResult InspectDocument(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var physical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "path"));
        var (docObj, hasThumb) = FigCraftArchiveIo.LoadDocumentJson(physical);
        var nodesObj = docObj["nodes"] as JsonObject;
        var result = new JsonObject
        {
            ["name"] = docObj["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(physical),
            ["format"] = docObj["format"]?.GetValue<string>() ?? "figcraft",
            ["version"] = docObj["version"]?.DeepClone() ?? 1,
            ["physicalPath"] = physical,
            ["hasThumbnail"] = hasThumb,
            ["totalNodes"] = nodesObj?.Count ?? 0,
            ["pages"] = FigCraftArchiveIo.ExtractPageSummaries(docObj),
            ["components"] = FigCraftToolInspectors.CollectComponents(nodesObj),
            ["styles"] = FigCraftToolInspectors.CollectStyles(docObj["styles"] as JsonArray),
            ["variableCollections"] = FigCraftToolInspectors.CollectCollections(docObj),
        };
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(result), []);
    }

    public static ToolResult SearchNodes(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var query = FigCraftArchiveIo.GetString(args, "query") ?? string.Empty;
        var typeFilter = FigCraftArchiveIo.GetString(args, "type");
        var limit = args.TryGetProperty("limit", out var limEl) && limEl.TryGetInt32(out var l) ? Math.Clamp(l, 1, 100) : 30;
        var physical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "path"));
        var (docObj, _) = FigCraftArchiveIo.LoadDocumentJson(physical);
        var hits = FigCraftToolInspectors.CollectSearchHits(docObj["nodes"] as JsonObject, query, typeFilter, limit);
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(new JsonObject { ["count"] = hits.Count, ["hits"] = hits }), []);
    }

    public static ToolResult ReadNode(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var nodeId = FigCraftArchiveIo.GetInt(args, "nodeId") ?? throw new ArgumentException("nodeId is required.");
        var physical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "path"));
        var (docObj, _) = FigCraftArchiveIo.LoadDocumentJson(physical);
        var nodesObj = docObj["nodes"] as JsonObject ?? throw new InvalidDataException("Document contains no nodes map.");
        var node = nodesObj[nodeId.ToString(CultureInfo.InvariantCulture)] as JsonObject ?? throw new KeyNotFoundException($"Node {nodeId} was not found in '{Path.GetFileName(physical)}'.");
        var payload = new JsonObject { ["node"] = node.DeepClone(), ["resolvedChildren"] = FigCraftToolInspectors.CollectChildSummaries(node, nodesObj) };
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(payload), []);
    }

    public static ToolResult ReadCodeConnect(ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain, BrainId brain, JsonElement args)
    {
        var filter = FigCraftArchiveIo.GetString(args, "componentFilter");
        var designDir = openByBrain.TryGetValue(brain.Value, out var active) && !string.IsNullOrWhiteSpace(active.CompanionDirectory)
            ? active.CompanionDirectory!
            : FigCraftPathResolver.ResolveDefaultDesignDirectory();
        if (string.IsNullOrWhiteSpace(designDir) || !Directory.Exists(designDir))
        {
            return new ToolResult(true, "No companion design directory with figcraft.connect.json was found.", []);
        }
        var payload = new JsonObject
        {
            ["designDirectory"] = designDir,
            ["uiKitFile"] = Path.Combine(designDir, "intochat-ui-kit.figcraft"),
            ["standingDesignLaws"] = FigCraftToolInspectors.StandingLaws(),
            ["codeConnectLinks"] = FigCraftToolInspectors.LoadConnectLinks(Path.Combine(designDir, "figcraft.connect.json"), filter),
        };
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(payload), []);
    }

    public static ToolResult SyncWindowsDesign(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var winFull = Path.GetFullPath((FigCraftArchiveIo.GetString(args, "windowsPath") ?? throw new ArgumentException("windowsPath is required.")).Trim());
        FigCraftPathResolver.EnsureAllowedHostPath(winFull, brain, workspaceMountRoot, allowExportExtensions: false);
        var direction = (FigCraftArchiveIo.GetString(args, "direction") ?? "import").Trim().ToLowerInvariant();
        var wsRaw = FigCraftArchiveIo.GetString(args, "workspacePath") ?? $"/work/design/{Path.GetFileName(winFull)}";
        var stagedFull = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, wsRaw, allowNonExistent: true);
        var storedPath = ArtCraftWorkspaceMount.ToStoredPath(wsRaw);
        ExecuteSyncCopy(openByBrain, brain, direction, winFull, stagedFull, storedPath);
        var res = new JsonObject
        {
            ["ok"] = true,
            ["direction"] = direction,
            ["windowsPath"] = winFull,
            ["stagedWorkspacePath"] = stagedFull,
            ["storedPath"] = storedPath,
            ["studioWebUrl"] = $"/artcraft/figcraft/?doc={Uri.EscapeDataString(storedPath)}",
            ["bytes"] = new FileInfo(direction == "export" ? winFull : stagedFull).Length,
        };
        return new ToolResult(false, FigCraftArchiveIo.SerializeNode(res), []);
    }

    private static void ExecuteSyncCopy(ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain, BrainId brain, string direction, string winFull, string stagedFull, string storedPath)
    {
        var src = direction == "export" ? stagedFull : winFull;
        var dst = direction == "export" ? winFull : stagedFull;
        if (!File.Exists(src)) { throw new FileNotFoundException($"Design file '{src}' was not found."); }
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        File.Copy(src, dst, overwrite: true);
        if (direction != "export") { openByBrain[brain.Value] = new ActiveFigCraftDocument(stagedFull, storedPath, Path.GetDirectoryName(winFull)); }
    }

    private static void CopyIfDifferent(string source, string target)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) { return; }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }
}
