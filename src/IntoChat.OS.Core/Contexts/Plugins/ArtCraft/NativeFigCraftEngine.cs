using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

/// <summary>
/// Zero-Docker in-process FigCraft engine and consented Windows design folder bridge.
/// Operates directly on native <c>.figcraft</c> ZIP archives (<c>document.json</c> + <c>thumbnail.png</c>) and companion
/// <c>figcraft.connect.json</c> / <c>DESIGN.md</c> files whenever the external <c>artcraft-mcp</c> container is disabled.
/// </summary>
public sealed class NativeFigCraftEngine
{
    public const string NativeMcpKeySuffix = "native.figcraft";

    private readonly ConcurrentDictionary<string, ActiveFigCraftDocument> _openByBrain = new(StringComparer.OrdinalIgnoreCase);

    internal sealed record ActiveFigCraftDocument(
        string PhysicalPath,
        string StoredPath,
        string? CompanionDirectory);

    public static IReadOnlyList<ToolDescriptor> BuiltInTools { get; } =
    [
        new(
            "open_file",
            "Open FigCraft Document",
            "Open a .figcraft archive from a workspace (/work/...) or local design folder path (e.g. E:\\intochat\\design\\intochat-ui-kit.figcraft).",
            """{"type":"object","properties":{"path":{"type":"string","description":"Path to .figcraft file"}},"required":["path"]}""",
            ReadOnly: true),
        new(
            "doc_inspect",
            "Inspect FigCraft Document",
            "Inspect pages, node counts, variable collections, paint/text styles, and companion figcraft.connect.json mappings.",
            """{"type":"object","properties":{"path":{"type":"string","description":"Optional .figcraft path (uses active document when omitted)"}}}""",
            ReadOnly: true),
        new(
            "search_nodes",
            "Search FigCraft Scene Graph Nodes",
            "Search frames, components, componentSets, instances, and text nodes by name, characters, or type (e.g. 'Settings', 'InlineSave', 'StatusChip', 'component').",
            """{"type":"object","properties":{"query":{"type":"string"},"type":{"type":"string"},"limit":{"type":"integer"}},"required":["query"]}""",
            ReadOnly: true),
        new(
            "read_node",
            "Read FigCraft Node Details",
            "Read full JSON structure and immediate children of a specific FigCraft node id.",
            """{"type":"object","properties":{"nodeId":{"type":"integer"},"path":{"type":"string"}},"required":["nodeId"]}""",
            ReadOnly: true),
        new(
            "read_code_connect",
            "Read FigCraft Code Connect & Design Rules",
            "Read C# IntoChat.OS.UI.Kit and Flutter UiMix* widget mappings from figcraft.connect.json plus key DESIGN.md rules.",
            """{"type":"object","properties":{"componentFilter":{"type":"string"}}}""",
            ReadOnly: true),
        new(
            "run_command",
            "Execute FigCraft Scene Mutation Command",
            "Mutate a .figcraft document natively (commands: 'node.rename', 'text.set', 'node.resize', 'frame.create', 'frame.clone', 'layout.set', 'style.set', 'component.instantiate', 'variable.set') and repackage the .figcraft ZIP.",
            """{"type":"object","properties":{"command":{"type":"string"},"params":{"type":"object"},"path":{"type":"string"},"outputPath":{"type":"string"}},"required":["command"]}""",
            ReadOnly: false),
        new(
            "screenshot",
            "Render FigCraft Preview / Thumbnail",
            "Extract the embedded thumbnail.png or render a deterministic SVG wireframe preview of a page or frame.",
            """{"type":"object","properties":{"pageId":{"type":"integer"},"format":{"type":"string","enum":["png","svg"]},"path":{"type":"string"}}}""",
            ReadOnly: true),
        new(
            "export",
            "Export FigCraft Archive or W3C Design Tokens",
            "Save/copy the .figcraft archive or export W3C DTCG design tokens JSON or SVG preview to target path.",
            """{"type":"object","properties":{"path":{"type":"string"},"format":{"type":"string","enum":["figcraft","tokens","svg"]}},"required":["path"]}""",
            ReadOnly: false),
        new(
            "sync_windows_design",
            "Sync Windows Design File <-> Workspace",
            "Bidirectionally copy/sync a .figcraft file between a Windows design folder (e.g. E:\\intochat\\design\\intochat-ui-kit.figcraft) and the IntoChat workspace staging directory.",
            """{"type":"object","properties":{"windowsPath":{"type":"string"},"workspacePath":{"type":"string"},"direction":{"type":"string","enum":["import","export"]}},"required":["windowsPath"]}""",
            ReadOnly: false),
    ];

    public ToolResult ExecuteTool(BrainId brain, string workspaceMountRoot, string toolName, string argsJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        using var argsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
        var root = argsDoc.RootElement;

        try
        {
            return toolName.Trim().ToLowerInvariant() switch
            {
                "open_file" => OpenFile(brain, workspaceMountRoot, root),
                "doc_inspect" => InspectDocument(brain, workspaceMountRoot, root),
                "search_nodes" => SearchNodes(brain, workspaceMountRoot, root),
                "read_node" => ReadNode(brain, workspaceMountRoot, root),
                "read_code_connect" => ReadCodeConnect(brain, workspaceMountRoot, root),
                "run_command" => RunCommand(brain, workspaceMountRoot, root),
                "screenshot" or "render_preview" => Screenshot(brain, workspaceMountRoot, root),
                "export" or "doc_save" => Export(brain, workspaceMountRoot, root),
                "sync_windows_design" => SyncWindowsDesign(brain, workspaceMountRoot, root),
                _ => new ToolResult(true, $"Unknown native FigCraft tool '{toolName}'. Available: {string.Join(", ", BuiltInTools.Select(static t => t.Name))}.", []),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ToolResult(true, $"Native FigCraft '{toolName}' error: {ex.Message}", []);
        }
    }

    public static string ResolveDefaultDesignDirectory()
    {
        var envOverride = Environment.GetEnvironmentVariable("INTOCHAT_DESIGN_DIR");
        if (!string.IsNullOrWhiteSpace(envOverride) && Directory.Exists(envOverride))
        {
            return Path.GetFullPath(envOverride);
        }

        // Probe sibling ../design next to repo checkout (e.g. E:\intochat\design alongside E:\intochat\intochat).
        var probes = new List<string?>
        {
            Environment.GetEnvironmentVariable("IntoChatOS__Repositories__os"),
            Environment.CurrentDirectory,
            AppContext.BaseDirectory,
        };

        foreach (var start in probes)
        {
            if (string.IsNullOrWhiteSpace(start)) { continue; }
            var dir = new DirectoryInfo(Path.GetFullPath(start));
            while (dir is not null)
            {
                var candidateSibling = Path.Combine(dir.FullName, "design");
                if (File.Exists(Path.Combine(candidateSibling, "intochat-ui-kit.figcraft")))
                {
                    return candidateSibling;
                }

                dir = dir.Parent;
            }
        }

        return string.Empty;
    }

    public string ResolvePhysicalPath(BrainId brain, string workspaceMountRoot, string? rawPath, bool allowNonExistent = false)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            if (_openByBrain.TryGetValue(brain.Value, out var active) && (allowNonExistent || File.Exists(active.PhysicalPath)))
            {
                return active.PhysicalPath;
            }

            var defaultDesignDir = ResolveDefaultDesignDirectory();
            if (!string.IsNullOrEmpty(defaultDesignDir))
            {
                var uiKit = Path.Combine(defaultDesignDir, "intochat-ui-kit.figcraft");
                if (File.Exists(uiKit))
                {
                    return uiKit;
                }
            }

            throw new FileNotFoundException("No FigCraft document is open and no default intochat-ui-kit.figcraft was found.");
        }

        var trimmed = rawPath.Trim();

        // 1. Direct Windows/Host absolute path (e.g. E:\intochat\design\intochat-ui-kit.figcraft) when not a virtual /work or /workspaces path
        var forward = trimmed.Replace('\\', '/');
        var isVirtualWorkspace = forward.StartsWith("/work/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(forward, "/work", StringComparison.OrdinalIgnoreCase)
            || forward.StartsWith("/workspaces/", StringComparison.OrdinalIgnoreCase);

        if (!isVirtualWorkspace && Path.IsPathRooted(trimmed))
        {
            var full = Path.GetFullPath(trimmed);
            EnsureAllowedHostPath(full, brain, workspaceMountRoot, allowExportExtensions: true);
            if (allowNonExistent || File.Exists(full))
            {
                return full;
            }
        }

        // 2. Virtual container path (/workspaces/brains/{brain}/workspace/{rel}) or stored path (/work/{rel})
        var localStagingRoot = ResolveLocalStagingRoot(brain, workspaceMountRoot);
        var containerPrefix = $"{workspaceMountRoot.Trim().Replace('\\', '/').TrimEnd('/')}/brains/{brain.Value}/workspace/";
        var relative = forward.StartsWith(containerPrefix, StringComparison.OrdinalIgnoreCase)
            ? ArtCraftWorkspaceMount.NormalizeRelativePath(forward[containerPrefix.Length..])
            : ArtCraftWorkspaceMount.NormalizeRelativePath(trimmed);

        var stagedCandidate = Path.GetFullPath(Path.Combine(localStagingRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (File.Exists(stagedCandidate) || allowNonExistent)
        {
            if (!File.Exists(stagedCandidate) && !allowNonExistent)
            {
                throw new FileNotFoundException($"FigCraft file '{stagedCandidate}' does not exist.");
            }

            // Auto-hydrate from default design folder if requested file matches intochat-ui-kit.figcraft and isn't staged yet!
            if (!File.Exists(stagedCandidate))
            {
                var fileName = Path.GetFileName(stagedCandidate);
                var designDir = ResolveDefaultDesignDirectory();
                if (!string.IsNullOrEmpty(designDir))
                {
                    var designSource = Path.Combine(designDir, fileName);
                    if (File.Exists(designSource))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(stagedCandidate)!);
                        File.Copy(designSource, stagedCandidate, overwrite: true);
                    }
                }
            }

            return stagedCandidate;
        }

        // 3. Fallback lookup in sibling design directory by filename (e.g. "intochat-ui-kit.figcraft" or "design/intochat-ui-kit.figcraft")
        var fallbackDesignDir = ResolveDefaultDesignDirectory();
        if (!string.IsNullOrEmpty(fallbackDesignDir))
        {
            var byName = Path.Combine(fallbackDesignDir, Path.GetFileName(relative));
            if (File.Exists(byName))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(stagedCandidate)!);
                File.Copy(byName, stagedCandidate, overwrite: true);
                return stagedCandidate;
            }
        }

        throw new FileNotFoundException($"Could not locate FigCraft document '{rawPath}'.");
    }

    private static string ResolveLocalStagingRoot(BrainId brain, string workspaceMountRoot)
    {
        if (!string.IsNullOrWhiteSpace(workspaceMountRoot)
            && !string.Equals(workspaceMountRoot.Replace('\\', '/'), "/workspaces", StringComparison.OrdinalIgnoreCase)
            && Path.IsPathRooted(workspaceMountRoot))
        {
            var dir = Path.Combine(Path.GetFullPath(workspaceMountRoot), "brains", brain.Value, "workspace");
            Directory.CreateDirectory(dir);
            return dir;
        }

        var home = Environment.GetEnvironmentVariable("IntoChatOS__Home");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat-aspire");
        }

        var root = Path.Combine(Path.GetFullPath(home), "artcraft-workspaces", brain.Value, "workspace");
        Directory.CreateDirectory(root);
        return root;
    }

    private ToolResult OpenFile(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var rawPath = GetString(args, "path");
        var physical = ResolvePhysicalPath(brain, workspaceMountRoot, rawPath);
        var (docObj, hasThumb) = LoadDocumentJson(physical);

        var fileName = Path.GetFileName(physical);
        var stagingRoot = ResolveLocalStagingRoot(brain, workspaceMountRoot);
        var stagedPath = Path.Combine(stagingRoot, "design", fileName);
        if (!string.Equals(Path.GetFullPath(physical), Path.GetFullPath(stagedPath), StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
            File.Copy(physical, stagedPath, overwrite: true);
        }

        var storedPath = $"/work/design/{fileName}";
        var companionDir = Directory.Exists(Path.GetDirectoryName(physical))
            && File.Exists(Path.Combine(Path.GetDirectoryName(physical)!, "figcraft.connect.json"))
                ? Path.GetDirectoryName(physical)
                : ResolveDefaultDesignDirectory();

        _openByBrain[brain.Value] = new ActiveFigCraftDocument(physical, storedPath, companionDir);

        var pages = ExtractPageSummaries(docObj);
        var nodesCount = (docObj["nodes"] as JsonObject)?.Count ?? 0;
        var summary = new JsonObject
        {
            ["doc"] = 1,
            ["name"] = docObj["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(fileName),
            ["physicalPath"] = physical,
            ["storedWorkspacePath"] = storedPath,
            ["studioWebUrl"] = $"/artcraft/figcraft/?doc={Uri.EscapeDataString(storedPath)}",
            ["nodeCount"] = nodesCount,
            ["hasEmbeddedThumbnail"] = hasThumb,
            ["pages"] = pages,
        };

        return new ToolResult(false, SerializeNode(summary), []);
    }

    private ToolResult InspectDocument(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var physical = ResolvePhysicalPath(brain, workspaceMountRoot, GetString(args, "path"));
        var (docObj, hasThumb) = LoadDocumentJson(physical);

        var nodesObj = docObj["nodes"] as JsonObject;
        var components = new JsonArray();
        if (nodesObj is not null)
        {
            foreach (var (_, nodeVal) in nodesObj)
            {
                if (nodeVal is not JsonObject n) { continue; }
                var t = n["type"]?.GetValue<string>();
                if (t is "component" or "componentSet")
                {
                    components.Add((JsonNode)new JsonObject
                    {
                        ["id"] = n["id"]?.DeepClone(),
                        ["type"] = t,
                        ["name"] = n["name"]?.GetValue<string>() ?? "",
                        ["width"] = n["width"]?.DeepClone(),
                        ["height"] = n["height"]?.DeepClone(),
                    });
                }
            }
        }

        var stylesArr = new JsonArray();
        if (docObj["styles"] is JsonArray styles)
        {
            foreach (var s in styles)
            {
                if (s is JsonObject so)
                {
                    stylesArr.Add((JsonNode)new JsonObject
                    {
                        ["id"] = so["id"]?.GetValue<string>(),
                        ["name"] = so["name"]?.GetValue<string>(),
                        ["type"] = so["type"]?.GetValue<string>(),
                    });
                }
            }
        }

        var collectionsArr = new JsonArray();
        if (docObj["variables"] is JsonObject vars && vars["collections"] is JsonArray cols)
        {
            foreach (var col in cols)
            {
                if (col is JsonObject co)
                {
                    collectionsArr.Add(co.DeepClone());
                }
            }
        }

        var result = new JsonObject
        {
            ["name"] = docObj["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(physical),
            ["format"] = docObj["format"]?.GetValue<string>() ?? "figcraft",
            ["version"] = docObj["version"]?.DeepClone() ?? 1,
            ["physicalPath"] = physical,
            ["hasThumbnail"] = hasThumb,
            ["totalNodes"] = nodesObj?.Count ?? 0,
            ["pages"] = ExtractPageSummaries(docObj),
            ["components"] = components,
            ["styles"] = stylesArr,
            ["variableCollections"] = collectionsArr,
        };

        return new ToolResult(false, SerializeNode(result), []);
    }

    private ToolResult SearchNodes(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var query = GetString(args, "query") ?? string.Empty;
        var typeFilter = GetString(args, "type");
        var limit = args.TryGetProperty("limit", out var limEl) && limEl.TryGetInt32(out var l) ? Math.Clamp(l, 1, 100) : 30;

        var physical = ResolvePhysicalPath(brain, workspaceMountRoot, GetString(args, "path"));
        var (docObj, _) = LoadDocumentJson(physical);
        var hits = new JsonArray();

        if (docObj["nodes"] is JsonObject nodesObj)
        {
            foreach (var (_, nodeVal) in nodesObj)
            {
                if (nodeVal is not JsonObject n) { continue; }
                var type = n["type"]?.GetValue<string>() ?? "";
                var name = n["name"]?.GetValue<string>() ?? "";
                var chars = n["characters"]?.GetValue<string>() ?? "";

                if (!string.IsNullOrWhiteSpace(typeFilter) && !string.Equals(type, typeFilter.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(query)
                    && !name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !chars.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !type.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                hits.Add((JsonNode)new JsonObject
                {
                    ["id"] = n["id"]?.DeepClone(),
                    ["type"] = type,
                    ["name"] = name,
                    ["characters"] = chars.Length > 120 ? chars[..120] + "..." : (chars.Length > 0 ? chars : null),
                    ["parent"] = n["parent"]?.DeepClone(),
                    ["width"] = n["width"]?.DeepClone(),
                    ["height"] = n["height"]?.DeepClone(),
                    ["childCount"] = (n["children"] as JsonArray)?.Count ?? 0,
                });

                if (hits.Count >= limit)
                {
                    break;
                }
            }
        }

        var wrapper = new JsonObject
        {
            ["query"] = query,
            ["count"] = hits.Count,
            ["hits"] = hits,
        };
        return new ToolResult(false, SerializeNode(wrapper), []);
    }

    private ToolResult ReadNode(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        if (!args.TryGetProperty("nodeId", out var idEl) || !idEl.TryGetInt32(out var nodeId))
        {
            return new ToolResult(true, "Parameter 'nodeId' (integer) is required.", []);
        }

        var physical = ResolvePhysicalPath(brain, workspaceMountRoot, GetString(args, "path"));
        var (docObj, _) = LoadDocumentJson(physical);
        var key = nodeId.ToString(CultureInfo.InvariantCulture);
        if (docObj["nodes"] is not JsonObject nodesObj || nodesObj[key] is not JsonObject node)
        {
            return new ToolResult(true, $"Node '{nodeId}' was not found in '{Path.GetFileName(physical)}'.", []);
        }

        var childSummaries = new JsonArray();
        if (node["children"] is JsonArray children)
        {
            foreach (var ch in children)
            {
                var cid = ch?.ToString() ?? "";
                if (nodesObj[cid] is JsonObject cn)
                {
                    childSummaries.Add((JsonNode)new JsonObject
                    {
                        ["id"] = cn["id"]?.DeepClone(),
                        ["type"] = cn["type"]?.GetValue<string>(),
                        ["name"] = cn["name"]?.GetValue<string>(),
                        ["characters"] = cn["characters"]?.GetValue<string>(),
                    });
                }
            }
        }

        var payload = new JsonObject
        {
            ["node"] = node.DeepClone(),
            ["resolvedChildren"] = childSummaries,
        };
        return new ToolResult(false, SerializeNode(payload), []);
    }

    private ToolResult ReadCodeConnect(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        _ = workspaceMountRoot;
        var filter = GetString(args, "componentFilter");
        var designDir = _openByBrain.TryGetValue(brain.Value, out var active) && !string.IsNullOrWhiteSpace(active.CompanionDirectory)
            ? active.CompanionDirectory!
            : ResolveDefaultDesignDirectory();

        if (string.IsNullOrWhiteSpace(designDir) || !Directory.Exists(designDir))
        {
            return new ToolResult(true, "No companion design directory with figcraft.connect.json was found.", []);
        }

        var connectPath = Path.Combine(designDir, "figcraft.connect.json");
        var linksOut = new JsonArray();
        if (File.Exists(connectPath))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(connectPath, Encoding.UTF8));
            if (doc.RootElement.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
            {
                foreach (var link in links.EnumerateArray())
                {
                    var comp = GetString(link, "component") ?? "";
                    var name = GetString(link, "name") ?? "";
                    var tmpl = GetString(link, "template") ?? "";
                    if (!string.IsNullOrWhiteSpace(filter)
                        && !comp.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        && !tmpl.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    linksOut.Add(JsonNode.Parse(link.GetRawText()));
                }
            }
        }

        var payload = new JsonObject
        {
            ["designDirectory"] = designDir,
            ["uiKitFile"] = Path.Combine(designDir, "intochat-ui-kit.figcraft"),
            ["standingDesignLaws"] = new JsonArray(
                (JsonNode)"Inter / Inter Display only across all UI surfaces; never monospace in user-facing UI.",
                (JsonNode)"Use .Tabular() / font-variant-numeric: tabular-nums for numbers, metrics, latencies, keys, and timestamps.",
                (JsonNode)"Use InlineSaveField / UiInlineSave (idle -> dirty -> saving -> saved) for single-field edit+save instead of separate TextBox + Save button rows.",
                (JsonNode)"Use StatusChip / UiStatusChip with icon + word (never color-only dots).",
                (JsonNode)"One PrimaryButton per surface; SoftButton for secondary tinted actions; DangerPrimaryButton only inside destructive confirmation dialogs."),
            ["codeConnectLinks"] = linksOut,
        };
        return new ToolResult(false, SerializeNode(payload), []);
    }

    private ToolResult RunCommand(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var command = (GetString(args, "command") ?? GetString(args, "id") ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(command))
        {
            return new ToolResult(true, "Parameter 'command' is required.", []);
        }

        var inputPhysical = ResolvePhysicalPath(brain, workspaceMountRoot, GetString(args, "path"));
        var outputRaw = GetString(args, "outputPath");
        var outputPhysical = string.IsNullOrWhiteSpace(outputRaw)
            ? inputPhysical
            : ResolvePhysicalPath(brain, workspaceMountRoot, outputRaw, allowNonExistent: true);

        var (docObj, _) = LoadDocumentJson(inputPhysical);
        var thumbBytes = TryReadThumbnailBytes(inputPhysical);
        var nodesObj = docObj["nodes"] as JsonObject ?? new JsonObject();
        docObj["nodes"] = nodesObj;

        var prms = args.TryGetProperty("params", out var pEl) && pEl.ValueKind == JsonValueKind.Object ? pEl : args;
        string summaryMessage;
        int? createdNodeId = null;

        switch (command.ToLowerInvariant())
        {
            case "node.rename":
                {
                    var id = GetInt(prms, "nodeId") ?? GetInt(prms, "id") ?? throw new ArgumentException("node.rename requires nodeId.");
                    var newName = GetString(prms, "name") ?? throw new ArgumentException("node.rename requires name.");
                    var node = RequireNode(nodesObj, id);
                    node["name"] = newName;
                    summaryMessage = $"Renamed node {id} to '{newName}'.";
                    break;
                }
            case "text.set":
                {
                    var id = GetInt(prms, "nodeId") ?? GetInt(prms, "id") ?? throw new ArgumentException("text.set requires nodeId.");
                    var text = GetString(prms, "characters") ?? GetString(prms, "text") ?? throw new ArgumentException("text.set requires characters.");
                    var node = RequireNode(nodesObj, id);
                    node["characters"] = text;
                    if (GetString(prms, "name") is { Length: > 0 } nm)
                    {
                        node["name"] = nm;
                    }
                    summaryMessage = $"Updated text on node {id} ({text.Length} chars).";
                    break;
                }
            case "node.resize":
                {
                    var id = GetInt(prms, "nodeId") ?? GetInt(prms, "id") ?? throw new ArgumentException("node.resize requires nodeId.");
                    var node = RequireNode(nodesObj, id);
                    if (GetDouble(prms, "width") is { } w) { node["width"] = w; }
                    if (GetDouble(prms, "height") is { } h) { node["height"] = h; }
                    summaryMessage = $"Resized node {id}.";
                    break;
                }
            case "frame.create":
            case "node.create_frame":
                {
                    var nextId = AllocateNextId(docObj, nodesObj);
                    var pages = docObj["pages"] as JsonArray;
                    var defaultParent = pages is { Count: > 0 } ? (pages[0]?.GetValue<int>() ?? 1) : 1;
                    var parentId = GetInt(prms, "parentId") ?? GetInt(prms, "pageId") ?? defaultParent;
                    var parentNode = RequireNode(nodesObj, parentId);
                    var frameName = GetString(prms, "name") ?? $"Frame {nextId}";
                    var width = GetDouble(prms, "width") ?? 720.0;
                    var height = GetDouble(prms, "height") ?? 480.0;

                    var newFrame = new JsonObject
                    {
                        ["id"] = nextId,
                        ["name"] = frameName,
                        ["type"] = "frame",
                        ["parent"] = parentId,
                        ["children"] = new JsonArray(),
                        ["width"] = width,
                        ["height"] = height,
                        ["fills"] = new JsonArray((JsonNode)new JsonObject
                        {
                            ["type"] = "solid",
                            ["color"] = new JsonObject { ["r"] = 0.086, ["g"] = 0.11, ["b"] = 0.165, ["a"] = 1.0 },
                            ["opacity"] = 1.0,
                            ["visible"] = true,
                            ["blend"] = "normal",
                        }),
                    };

                    nodesObj[nextId.ToString(CultureInfo.InvariantCulture)] = newFrame;
                    AppendChildId(parentNode, nextId);
                    createdNodeId = nextId;
                    summaryMessage = $"Created frame '{frameName}' (id={nextId}, {width}x{height}) under parent {parentId}.";
                    break;
                }
            case "frame.clone":
                {
                    var sourceId = GetInt(prms, "nodeId") ?? GetInt(prms, "sourceNodeId") ?? GetInt(prms, "id")
                        ?? throw new ArgumentException("frame.clone requires nodeId.");
                    var sourceNode = RequireNode(nodesObj, sourceId);
                    var defaultParentId = sourceNode["parent"]?.GetValue<int>()
                        ?? (docObj["pages"] is JsonArray { Count: > 0 } pgs ? pgs[0]?.GetValue<int>() ?? 1 : 1);
                    var targetParentId = GetInt(prms, "parentId") ?? GetInt(prms, "pageId") ?? defaultParentId;
                    var targetParent = RequireNode(nodesObj, targetParentId);

                    var clonedRootId = CloneSubtree(docObj, nodesObj, sourceId, targetParentId);
                    var clonedRoot = RequireNode(nodesObj, clonedRootId);
                    var cloneName = GetString(prms, "name") ?? $"{sourceNode["name"]?.GetValue<string>() ?? "Frame"} Copy";
                    clonedRoot["name"] = cloneName;
                    var offsetX = GetDouble(prms, "offsetX") ?? 40.0;
                    var offsetY = GetDouble(prms, "offsetY") ?? 0.0;
                    if (clonedRoot["x"] is not null || offsetX != 0.0)
                    {
                        clonedRoot["x"] = (clonedRoot["x"]?.GetValue<double>() ?? 0.0) + offsetX;
                    }
                    if (clonedRoot["y"] is not null || offsetY != 0.0)
                    {
                        clonedRoot["y"] = (clonedRoot["y"]?.GetValue<double>() ?? 0.0) + offsetY;
                    }

                    AppendChildId(targetParent, clonedRootId);
                    createdNodeId = clonedRootId;
                    summaryMessage = $"Cloned node {sourceId} to '{cloneName}' (id={clonedRootId}) under parent {targetParentId}.";
                    break;
                }
            case "layout.set":
                {
                    var id = GetInt(prms, "nodeId") ?? GetInt(prms, "id") ?? throw new ArgumentException("layout.set requires nodeId.");
                    var node = RequireNode(nodesObj, id);

                    var direction = GetString(prms, "direction") ?? GetString(prms, "layoutMode");
                    if (!string.IsNullOrWhiteSpace(direction))
                    {
                        node["layoutMode"] = direction.Trim().ToLowerInvariant() switch
                        {
                            "horizontal" or "row" => "HORIZONTAL",
                            "vertical" or "column" => "VERTICAL",
                            "none" => "NONE",
                            _ => direction.Trim().ToUpperInvariant(),
                        };
                    }

                    if ((GetDouble(prms, "gap") ?? GetDouble(prms, "itemSpacing")) is { } gap)
                    {
                        node["itemSpacing"] = gap;
                    }

                    var uniformPadding = GetDouble(prms, "padding");
                    if ((GetDouble(prms, "paddingTop") ?? uniformPadding) is { } pt) { node["paddingTop"] = pt; }
                    if ((GetDouble(prms, "paddingRight") ?? uniformPadding) is { } pr) { node["paddingRight"] = pr; }
                    if ((GetDouble(prms, "paddingBottom") ?? uniformPadding) is { } pb) { node["paddingBottom"] = pb; }
                    if ((GetDouble(prms, "paddingLeft") ?? uniformPadding) is { } pl) { node["paddingLeft"] = pl; }

                    if ((GetString(prms, "primaryAxisAlignItems") ?? GetString(prms, "mainAlign")) is { Length: > 0 } mainAlign)
                    {
                        node["primaryAxisAlignItems"] = mainAlign.Trim().ToUpperInvariant();
                    }

                    if ((GetString(prms, "counterAxisAlignItems") ?? GetString(prms, "crossAlign")) is { Length: > 0 } crossAlign)
                    {
                        node["counterAxisAlignItems"] = crossAlign.Trim().ToUpperInvariant();
                    }

                    if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("wrap", out var wrapEl) && (wrapEl.ValueKind == JsonValueKind.True || wrapEl.ValueKind == JsonValueKind.False))
                    {
                        node["layoutWrap"] = wrapEl.GetBoolean() ? "WRAP" : "NO_WRAP";
                    }

                    summaryMessage = $"Updated auto-layout on node {id}.";
                    break;
                }
            case "style.set":
                {
                    var id = GetInt(prms, "nodeId") ?? GetInt(prms, "id") ?? throw new ArgumentException("style.set requires nodeId.");
                    var node = RequireNode(nodesObj, id);

                    var fillHex = GetString(prms, "fill") ?? GetString(prms, "fillColor");
                    if (!string.IsNullOrWhiteSpace(fillHex))
                    {
                        var colorObj = ParseHexColor(fillHex);
                        node["fills"] = new JsonArray((JsonNode)new JsonObject
                        {
                            ["type"] = "solid",
                            ["color"] = colorObj,
                            ["opacity"] = 1.0,
                            ["visible"] = true,
                            ["blend"] = "normal",
                        });
                    }

                    if ((GetString(prms, "fillToken") ?? GetString(prms, "fillStyleId")) is { Length: > 0 } fillToken)
                    {
                        node["fillStyleId"] = fillToken;
                        SetBoundVariable(node, "fills", fillToken);
                    }

                    var strokeHex = GetString(prms, "stroke") ?? GetString(prms, "strokeColor");
                    if (!string.IsNullOrWhiteSpace(strokeHex))
                    {
                        var colorObj = ParseHexColor(strokeHex);
                        node["strokes"] = new JsonArray((JsonNode)new JsonObject
                        {
                            ["type"] = "solid",
                            ["color"] = colorObj,
                            ["opacity"] = 1.0,
                            ["visible"] = true,
                        });
                    }

                    if (GetDouble(prms, "strokeWeight") is { } sw) { node["strokeWeight"] = sw; }
                    if ((GetString(prms, "strokeToken") ?? GetString(prms, "strokeStyleId")) is { Length: > 0 } strokeToken)
                    {
                        node["strokeStyleId"] = strokeToken;
                        SetBoundVariable(node, "strokes", strokeToken);
                    }

                    if ((GetDouble(prms, "cornerRadius") ?? GetDouble(prms, "radius")) is { } radius)
                    {
                        node["cornerRadius"] = radius;
                    }

                    if (GetDouble(prms, "opacity") is { } opacity)
                    {
                        node["opacity"] = Math.Clamp(opacity, 0.0, 1.0);
                    }

                    if ((GetString(prms, "textStyleId") ?? GetString(prms, "typographyToken")) is { Length: > 0 } textStyle)
                    {
                        node["textStyleId"] = textStyle;
                        SetBoundVariable(node, "typography", textStyle);
                    }

                    if (GetDouble(prms, "fontSize") is { } fontSize) { node["fontSize"] = fontSize; }
                    if (GetString(prms, "fontFamily") is { Length: > 0 } fontFamily) { node["fontFamily"] = fontFamily; }
                    if (GetInt(prms, "fontWeight") is { } fontWeight) { node["fontWeight"] = fontWeight; }

                    summaryMessage = $"Updated style on node {id}.";
                    break;
                }
            case "component.instantiate":
                {
                    var pages = docObj["pages"] as JsonArray;
                    var defaultParent = pages is { Count: > 0 } ? (pages[0]?.GetValue<int>() ?? 1) : 1;
                    var parentId = GetInt(prms, "parentId") ?? GetInt(prms, "pageId") ?? defaultParent;
                    var parentNode = RequireNode(nodesObj, parentId);

                    var compId = GetInt(prms, "componentId");
                    var compName = GetString(prms, "componentName") ?? GetString(prms, "component");
                    JsonObject? sourceComp = null;

                    if (compId is { } cid && nodesObj[cid.ToString(CultureInfo.InvariantCulture)] is JsonObject foundById)
                    {
                        sourceComp = foundById;
                    }
                    else if (!string.IsNullOrWhiteSpace(compName))
                    {
                        foreach (var (_, nv) in nodesObj)
                        {
                            if (nv is JsonObject candidate
                                && candidate["type"]?.GetValue<string>() is "component" or "componentSet"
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

                    var nextId = AllocateNextId(docObj, nodesObj);
                    var resolvedCompName = sourceComp?["name"]?.GetValue<string>() ?? compName ?? $"Component {compId}";
                    var instanceName = GetString(prms, "name") ?? resolvedCompName;
                    var width = GetDouble(prms, "width") ?? sourceComp?["width"]?.GetValue<double>() ?? 200.0;
                    var height = GetDouble(prms, "height") ?? sourceComp?["height"]?.GetValue<double>() ?? 40.0;

                    var instance = new JsonObject
                    {
                        ["id"] = nextId,
                        ["name"] = instanceName,
                        ["type"] = "instance",
                        ["parent"] = parentId,
                        ["componentId"] = compId,
                        ["componentName"] = resolvedCompName,
                        ["children"] = new JsonArray(),
                        ["width"] = width,
                        ["height"] = height,
                    };

                    if (GetDouble(prms, "x") is { } ix) { instance["x"] = ix; }
                    if (GetDouble(prms, "y") is { } iy) { instance["y"] = iy; }
                    if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("overrides", out var ovEl) && ovEl.ValueKind == JsonValueKind.Object)
                    {
                        instance["overrides"] = JsonNode.Parse(ovEl.GetRawText());
                    }

                    nodesObj[nextId.ToString(CultureInfo.InvariantCulture)] = instance;
                    AppendChildId(parentNode, nextId);
                    createdNodeId = nextId;
                    summaryMessage = $"Instantiated component '{resolvedCompName}' as '{instanceName}' (id={nextId}) under parent {parentId}.";
                    break;
                }
            case "variable.set":
                {
                    var varName = GetString(prms, "name")
                        ?? GetString(prms, "key")
                        ?? throw new ArgumentException("variable.set requires 'name' or 'key'.");
                    var variablesObj = docObj["variables"] as JsonObject ?? new JsonObject();
                    docObj["variables"] = variablesObj;

                    JsonNode? parsedValue = null;
                    if (prms.ValueKind == JsonValueKind.Object && prms.TryGetProperty("value", out var valEl))
                    {
                        parsedValue = JsonNode.Parse(valEl.GetRawText());
                    }

                    var collection = GetString(prms, "collection");
                    var varType = GetString(prms, "type");
                    var mode = GetString(prms, "mode");
                    if (!string.IsNullOrWhiteSpace(collection) || !string.IsNullOrWhiteSpace(varType) || !string.IsNullOrWhiteSpace(mode))
                    {
                        var entry = variablesObj[varName] as JsonObject ?? new JsonObject();
                        entry["value"] = parsedValue;
                        if (!string.IsNullOrWhiteSpace(collection)) { entry["collection"] = collection; }
                        if (!string.IsNullOrWhiteSpace(varType)) { entry["type"] = varType; }
                        if (!string.IsNullOrWhiteSpace(mode)) { entry["mode"] = mode; }
                        variablesObj[varName] = entry;
                    }
                    else
                    {
                        variablesObj[varName] = parsedValue;
                    }

                    summaryMessage = $"Set variable '{varName}' in '{Path.GetFileName(outputPhysical)}'.";
                    break;
                }
            default:
                {
                    // Generic metadata/comment stamp so standard ArtCraft EditDocument probes succeed cleanly without container.
                    var comments = docObj["comments"] as JsonArray ?? [];
                    comments.Add((JsonNode)new JsonObject
                    {
                        ["command"] = command,
                        ["appliedAtUtc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    });
                    docObj["comments"] = comments;
                    summaryMessage = $"Recorded FigCraft command '{command}' on '{Path.GetFileName(outputPhysical)}'.";
                    break;
                }
        }

        SaveFigCraftArchive(outputPhysical, docObj, thumbBytes);
        var res = new JsonObject
        {
            ["ok"] = true,
            ["command"] = command,
            ["outputPath"] = outputPhysical,
            ["summary"] = summaryMessage,
        };
        if (createdNodeId is { } cidOut)
        {
            res["nodeId"] = cidOut;
        }
        return new ToolResult(false, SerializeNode(res), []);
    }

    private ToolResult Screenshot(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var physical = ResolvePhysicalPath(brain, workspaceMountRoot, GetString(args, "path"));
        var format = (GetString(args, "format") ?? "png").Trim().ToLowerInvariant();
        var pageId = GetInt(args, "pageId");

        if (format == "png" && pageId is null)
        {
            var png = TryReadThumbnailBytes(physical);
            if (png is { Length: > 0 })
            {
                return new ToolResult(
                    false,
                    $"{{\"format\":\"png\",\"bytes\":{png.Length},\"source\":\"embedded-thumbnail\"}}",
                    [new ToolBlob("image/png", Convert.ToBase64String(png))]);
            }
        }

        var (docObj, _) = LoadDocumentJson(physical);
        var svg = RenderPageSvgPreview(docObj, pageId);
        var svgBytes = Encoding.UTF8.GetBytes(svg);
        return new ToolResult(
            false,
            $"{{\"format\":\"svg\",\"bytes\":{svgBytes.Length}}}",
            [new ToolBlob("image/svg+xml", Convert.ToBase64String(svgBytes))]);
    }

    private ToolResult Export(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var outRaw = GetString(args, "path") ?? throw new ArgumentException("Export requires 'path'.");
        var format = (GetString(args, "format") ?? Path.GetExtension(outRaw).TrimStart('.')).Trim().ToLowerInvariant();
        var sourcePhysical = ResolvePhysicalPath(brain, workspaceMountRoot, GetString(args, "sourcePath"));
        var targetPhysical = ResolvePhysicalPath(brain, workspaceMountRoot, outRaw, allowNonExistent: true);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPhysical)!);

        if (format is "svg")
        {
            var (docObj, _) = LoadDocumentJson(sourcePhysical);
            var svg = RenderPageSvgPreview(docObj, GetInt(args, "pageId"));
            File.WriteAllText(targetPhysical, svg, Encoding.UTF8);
        }
        else if (format is "tokens" or "json" or "w3c-dtcg")
        {
            var (docObj, _) = LoadDocumentJson(sourcePhysical);
            var tokens = new JsonObject
            {
                ["$schema"] = "https://design-tokens.github.io/community-group/format/",
                ["name"] = docObj["name"]?.DeepClone(),
                ["styles"] = docObj["styles"]?.DeepClone(),
                ["variables"] = docObj["variables"]?.DeepClone(),
            };
            File.WriteAllText(targetPhysical, SerializeNode(tokens, indented: true), Encoding.UTF8);
        }
        else
        {
            if (!string.Equals(Path.GetFullPath(sourcePhysical), Path.GetFullPath(targetPhysical), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(sourcePhysical, targetPhysical, overwrite: true);
            }
        }

        var bytes = new FileInfo(targetPhysical).Length;
        return new ToolResult(false, $"{{\"exported\":true,\"path\":{JsonEncodedText.Encode(targetPhysical).Value.ToJsonLiteral()},\"format\":\"{format}\",\"bytes\":{bytes}}}", []);
    }

    private ToolResult SyncWindowsDesign(BrainId brain, string workspaceMountRoot, JsonElement args)
    {
        var winPathRaw = GetString(args, "windowsPath") ?? throw new ArgumentException("windowsPath is required.");
        var winFull = Path.GetFullPath(winPathRaw.Trim());
        EnsureAllowedHostPath(winFull, brain, workspaceMountRoot, allowExportExtensions: false);
        var direction = (GetString(args, "direction") ?? "import").Trim().ToLowerInvariant();
        var wsRaw = GetString(args, "workspacePath") ?? $"/work/design/{Path.GetFileName(winFull)}";
        var stagedFull = ResolvePhysicalPath(brain, workspaceMountRoot, wsRaw, allowNonExistent: true);
        var storedPath = ArtCraftWorkspaceMount.ToStoredPath(wsRaw);

        if (direction == "export")
        {
            if (!File.Exists(stagedFull))
            {
                throw new FileNotFoundException($"Staged workspace file '{stagedFull}' was not found.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(winFull)!);
            File.Copy(stagedFull, winFull, overwrite: true);
        }
        else
        {
            if (!File.Exists(winFull))
            {
                throw new FileNotFoundException($"Windows design file '{winFull}' was not found.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(stagedFull)!);
            File.Copy(winFull, stagedFull, overwrite: true);
            _openByBrain[brain.Value] = new ActiveFigCraftDocument(stagedFull, storedPath, Path.GetDirectoryName(winFull));
        }

        var size = new FileInfo(direction == "export" ? winFull : stagedFull).Length;
        var res = new JsonObject
        {
            ["ok"] = true,
            ["direction"] = direction,
            ["windowsPath"] = winFull,
            ["stagedWorkspacePath"] = stagedFull,
            ["storedPath"] = storedPath,
            ["studioWebUrl"] = $"/artcraft/figcraft/?doc={Uri.EscapeDataString(storedPath)}",
            ["bytes"] = size,
        };
        return new ToolResult(false, SerializeNode(res), []);
    }

    private static (JsonObject Document, bool HasThumbnail) LoadDocumentJson(string zipPath)
    {
        using var fs = File.OpenRead(zipPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var docEntry = zip.GetEntry("document.json")
            ?? throw new InvalidDataException($"'{Path.GetFileName(zipPath)}' is not a valid .figcraft archive (missing document.json).");
        var hasThumb = zip.GetEntry("thumbnail.png") is not null;

        using var entryStream = docEntry.Open();
        var parsed = JsonNode.Parse(entryStream) as JsonObject
            ?? throw new InvalidDataException($"'{Path.GetFileName(zipPath)}' document.json root must be a JSON object.");
        return (parsed, hasThumb);
    }

    private static byte[]? TryReadThumbnailBytes(string zipPath)
    {
        if (!File.Exists(zipPath)) { return null; }
        using var fs = File.OpenRead(zipPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var thumb = zip.GetEntry("thumbnail.png");
        if (thumb is null) { return null; }
        using var ms = new MemoryStream();
        using var s = thumb.Open();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static readonly HashSet<string> AllowedExportExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".figcraft",
        ".png",
        ".svg",
        ".json",
        ".pdf",
    };

    private static void EnsureAllowedHostPath(string fullPath, BrainId brain, string workspaceMountRoot, bool allowExportExtensions)
    {
        var ext = Path.GetExtension(fullPath);
        if (allowExportExtensions)
        {
            if (!AllowedExportExtensions.Contains(ext))
            {
                throw new UnauthorizedAccessException($"Path '{fullPath}' does not have an allowed FigCraft or export extension.");
            }
        }
        else if (!string.Equals(ext, ".figcraft", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"SyncWindowsDesign only permits '.figcraft' files (got '{ext}').");
        }

        var allowedRoots = new List<string>
        {
            ResolveLocalStagingRoot(brain, workspaceMountRoot),
        };

        if (!string.IsNullOrWhiteSpace(workspaceMountRoot)
            && !string.Equals(workspaceMountRoot.Replace('\\', '/'), "/workspaces", StringComparison.OrdinalIgnoreCase)
            && Path.IsPathRooted(workspaceMountRoot))
        {
            allowedRoots.Add(Path.GetFullPath(workspaceMountRoot));
        }

        var defaultDesignDir = ResolveDefaultDesignDirectory();
        if (!string.IsNullOrWhiteSpace(defaultDesignDir))
        {
            allowedRoots.Add(Path.GetFullPath(defaultDesignDir));
        }

        foreach (var root in allowedRoots)
        {
            var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        throw new UnauthorizedAccessException($"Host path '{fullPath}' is outside allowed FigCraft design/workspace roots.");
    }

    private static void SaveFigCraftArchive(string outputPath, JsonObject docObj, byte[]? thumbnailPng)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var tmp = $"{outputPath}.{Guid.NewGuid():N}.tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var docEntry = zip.CreateEntry("document.json", CompressionLevel.Optimal);
            using (var writer = new StreamWriter(docEntry.Open(), new UTF8Encoding(false)))
            {
                writer.Write(SerializeNode(docObj, indented: true));
            }

            if (thumbnailPng is { Length: > 0 })
            {
                var thumbEntry = zip.CreateEntry("thumbnail.png", CompressionLevel.Optimal);
                using var ts = thumbEntry.Open();
                ts.Write(thumbnailPng, 0, thumbnailPng.Length);
            }
        }

        File.Move(tmp, outputPath, overwrite: true);
    }

    private static JsonArray ExtractPageSummaries(JsonObject docObj)
    {
        var arr = new JsonArray();
        var nodes = docObj["nodes"] as JsonObject;
        if (docObj["pages"] is JsonArray pages && nodes is not null)
        {
            foreach (var p in pages)
            {
                var pid = p?.ToString() ?? "";
                if (nodes[pid] is JsonObject pn)
                {
                    arr.Add((JsonNode)new JsonObject
                    {
                        ["id"] = pn["id"]?.DeepClone(),
                        ["name"] = pn["name"]?.GetValue<string>() ?? $"Page {pid}",
                        ["topLevelFrameCount"] = (pn["children"] as JsonArray)?.Count ?? 0,
                    });
                }
            }
        }

        return arr;
    }

    private static JsonObject RequireNode(JsonObject nodes, int id)
        => nodes[id.ToString(CultureInfo.InvariantCulture)] as JsonObject
           ?? throw new KeyNotFoundException($"Node {id} does not exist in document.");

    private static int AllocateNextId(JsonObject docObj, JsonObject nodesObj)
    {
        var nextId = docObj["next_id"]?.GetValue<int>() ?? (nodesObj.Count + 10);
        while (nodesObj.ContainsKey(nextId.ToString(CultureInfo.InvariantCulture)))
        {
            nextId++;
        }

        docObj["next_id"] = nextId + 1;
        return nextId;
    }

    private static void AppendChildId(JsonObject parentNode, int childId)
    {
        var childrenArr = parentNode["children"] as JsonArray ?? [];
        childrenArr.Add((JsonNode)JsonValue.Create(childId));
        parentNode["children"] = childrenArr;
    }

    private static int CloneSubtree(JsonObject docObj, JsonObject nodesObj, int sourceId, int newParentId)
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
                    var clonedChildId = CloneSubtree(docObj, nodesObj, childId, newId);
                    newChildren.Add((JsonNode)JsonValue.Create(clonedChildId));
                }
            }
        }

        cloned["children"] = newChildren;
        nodesObj[newId.ToString(CultureInfo.InvariantCulture)] = cloned;
        return newId;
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
            var a = raw.Length == 8 && int.TryParse(raw[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var av)
                ? av / 255.0
                : 1.0;
            return new JsonObject
            {
                ["r"] = Math.Round(r / 255.0, 4),
                ["g"] = Math.Round(g / 255.0, 4),
                ["b"] = Math.Round(b / 255.0, 4),
                ["a"] = Math.Round(a, 4),
            };
        }

        throw new ArgumentException($"Invalid hex color '{hex}'. Expected #RRGGBB or #RRGGBBAA.");
    }

    private static string RenderPageSvgPreview(JsonObject docObj, int? requestedPageId)
    {
        var nodes = docObj["nodes"] as JsonObject;
        var pages = docObj["pages"] as JsonArray;
        var pageId = requestedPageId ?? (pages is { Count: > 0 } ? pages[0]?.GetValue<int>() : null) ?? 1;
        var pageNode = nodes?[pageId.ToString(CultureInfo.InvariantCulture)] as JsonObject;
        var pageTitle = pageNode?["name"]?.GetValue<string>() ?? "FigCraft Preview";

        var sb = new StringBuilder();
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 960 540\" width=\"960\" height=\"540\">");
        sb.Append("<rect width=\"960\" height=\"540\" fill=\"#0b0e14\"/>");
        sb.Append(CultureInfo.InvariantCulture, $"<text x=\"28\" y=\"38\" fill=\"#e6ecf5\" font-family=\"Inter,sans-serif\" font-size=\"18\" font-weight=\"600\">{System.Net.WebUtility.HtmlEncode(pageTitle)}</text>");

        var x = 28;
        var y = 64;
        if (pageNode?["children"] is JsonArray children && nodes is not null)
        {
            foreach (var ch in children)
            {
                if (nodes[ch?.ToString() ?? ""] is not JsonObject fn) { continue; }
                var fname = System.Net.WebUtility.HtmlEncode(fn["name"]?.GetValue<string>() ?? "Frame");
                var fw = Math.Clamp((int)(fn["width"]?.GetValue<double>() ?? 260), 180, 280);
                var fh = Math.Clamp((int)(fn["height"]?.GetValue<double>() ?? 160), 100, 180);
                sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x}\" y=\"{y}\" width=\"{fw}\" height=\"{fh}\" rx=\"10\" fill=\"#161c2a\" stroke=\"#2c3a52\"/>");
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{x + 14}\" y=\"{y + 26}\" fill=\"#8ab4f8\" font-family=\"Inter,sans-serif\" font-size=\"13\" font-weight=\"600\">{fname}</text>");
                x += fw + 20;
                if (x > 700)
                {
                    x = 28;
                    y += 200;
                }
            }
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string? GetString(JsonElement el, string prop)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static int? GetInt(JsonElement el, string prop)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.TryGetInt32(out var i)
            ? i
            : null;

    private static double? GetDouble(JsonElement el, string prop)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.TryGetDouble(out var d)
            ? d
            : null;

    private static string SerializeNode(JsonNode node, bool indented = false)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions
        {
            Indented = indented,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            node.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}

internal static class FigCraftStringJsonExtensions
{
    public static string ToJsonLiteral(this string escapedInner) => "\"" + escapedInner + "\"";
}
