using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

public sealed class NativeFigCraftEngine(TimeProvider? timeProvider = null)
{
    public const string NativeMcpKeySuffix = "native.figcraft";

    private readonly ConcurrentDictionary<string, ActiveFigCraftDocument> _openByBrain = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    public static IReadOnlyList<ToolDescriptor> BuiltInTools { get; } =
    [
        new("open_file", "Open FigCraft Document",
            "Open a .figcraft archive from a workspace (/work/...) or local design folder path (e.g. E:\\intochat\\design\\intochat-ui-kit.figcraft).",
            """{"type":"object","properties":{"path":{"type":"string","description":"Path to .figcraft file"}},"required":["path"]}""", ReadOnly: true),
        new("doc_inspect", "Inspect FigCraft Document",
            "Inspect pages, node counts, variable collections, paint/text styles, and companion figcraft.connect.json mappings.",
            """{"type":"object","properties":{"path":{"type":"string","description":"Optional .figcraft path (uses active document when omitted)"}}}""", ReadOnly: true),
        new("search_nodes", "Search FigCraft Scene Graph Nodes",
            "Search frames, components, componentSets, instances, and text nodes by name, characters, or type (e.g. 'Settings', 'InlineSave', 'StatusChip', 'component').",
            """{"type":"object","properties":{"query":{"type":"string"},"type":{"type":"string"},"limit":{"type":"integer"}},"required":["query"]}""", ReadOnly: true),
        new("read_node", "Read FigCraft Node Details",
            "Read full JSON structure and immediate children of a specific FigCraft node id.",
            """{"type":"object","properties":{"nodeId":{"type":"integer"},"path":{"type":"string"}},"required":["nodeId"]}""", ReadOnly: true),
        new("read_code_connect", "Read FigCraft Code Connect & Design Rules",
            "Read C# IntoChat.OS.UI.Kit and Flutter UiMix* widget mappings from figcraft.connect.json plus key DESIGN.md rules.",
            """{"type":"object","properties":{"componentFilter":{"type":"string"}}}""", ReadOnly: true),
        new("run_command", "Execute FigCraft Scene Mutation Command",
            "Mutate a .figcraft document natively (commands: 'node.rename', 'text.set', 'node.resize', 'frame.create', 'frame.clone', 'layout.set', 'style.set', 'component.instantiate', 'variable.set') and repackage the .figcraft ZIP.",
            """{"type":"object","properties":{"command":{"type":"string"},"params":{"type":"object"},"path":{"type":"string"},"outputPath":{"type":"string"}},"required":["command"]}""", ReadOnly: false),
        new("screenshot", "Render FigCraft Preview / Thumbnail",
            "Extract the embedded thumbnail.png or render a deterministic SVG wireframe preview of a page or frame.",
            """{"type":"object","properties":{"pageId":{"type":"integer"},"format":{"type":"string","enum":["png","svg"]},"path":{"type":"string"}}}""", ReadOnly: true),
        new("export", "Export FigCraft Archive or W3C Design Tokens",
            "Save/copy the .figcraft archive or export W3C DTCG design tokens JSON or SVG preview to target path.",
            """{"type":"object","properties":{"path":{"type":"string"},"format":{"type":"string","enum":["figcraft","tokens","svg"]}},"required":["path"]}""", ReadOnly: false),
        new("sync_windows_design", "Sync Windows Design File <-> Workspace",
            "Bidirectionally copy/sync a .figcraft file between a Windows design folder (e.g. E:\\intochat\\design\\intochat-ui-kit.figcraft) and the IntoChat workspace staging directory.",
            """{"type":"object","properties":{"windowsPath":{"type":"string"},"workspacePath":{"type":"string"},"direction":{"type":"string","enum":["import","export"]}},"required":["windowsPath"]}""", ReadOnly: false),
    ];

    public NativeFigCraftEngine() : this(null) { }

    public static string ResolveDefaultDesignDirectory() => FigCraftPathResolver.ResolveDefaultDesignDirectory();

    public string ResolvePhysicalPath(BrainId brain, string workspaceMountRoot, string? rawPath, bool allowNonExistent = false)
        => FigCraftPathResolver.ResolvePhysicalPath(_openByBrain, brain, workspaceMountRoot, rawPath, allowNonExistent);

    public ToolResult ExecuteTool(BrainId brain, string workspaceMountRoot, string toolName, string argsJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        using var argsDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson);
        var root = argsDoc.RootElement;
        try
        {
            return toolName.Trim().ToLowerInvariant() switch
            {
                "open_file" => FigCraftToolRouter.OpenFile(_openByBrain, brain, workspaceMountRoot, root),
                "doc_inspect" => FigCraftToolRouter.InspectDocument(_openByBrain, brain, workspaceMountRoot, root),
                "search_nodes" => FigCraftToolRouter.SearchNodes(_openByBrain, brain, workspaceMountRoot, root),
                "read_node" => FigCraftToolRouter.ReadNode(_openByBrain, brain, workspaceMountRoot, root),
                "read_code_connect" => FigCraftToolRouter.ReadCodeConnect(_openByBrain, brain, root),
                "run_command" => FigCraftSceneMutator.RunCommand(_openByBrain, brain, workspaceMountRoot, root, _clock),
                "screenshot" or "render_preview" => FigCraftExporter.Screenshot(_openByBrain, brain, workspaceMountRoot, root),
                "export" or "doc_save" => FigCraftExporter.Export(_openByBrain, brain, workspaceMountRoot, root),
                "sync_windows_design" => FigCraftToolRouter.SyncWindowsDesign(_openByBrain, brain, workspaceMountRoot, root),
                _ => new ToolResult(true, $"Unknown native FigCraft tool '{toolName}'. Available: {string.Join(", ", BuiltInTools.Select(static t => t.Name))}.", []),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ToolResult(true, $"Native FigCraft '{toolName}' error: {ex.Message}", []);
        }
    }
}
