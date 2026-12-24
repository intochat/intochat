using System.ComponentModel;
using System.Text.Json;
using IntoChat.Neurons;
using IntoChat.Operations;
using IntoChat.Modules.Apps;
using IntoChat.Modules.ArtCraft;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Mcp;
using IntoChat.Capabilities.Storage;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed partial class ArtCraftTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<ArtCraftTools> logger,
    IStorageMounts? broker = null,
    IOperationsQuery? operations = null,
    IConfiguration? configuration = null,
    IStudioDocumentNotifier? notifier = null,
    TimeProvider? timeProvider = null) : KernelToolBase(caller, logger)
{
    internal const string StudiosListName = "artcraft_studios_list";
    internal const string ToolsListName = "artcraft_tools_list";
    internal const string ToolCallName = "artcraft_tool_call";
    internal const string WorkspaceListName = "artcraft_workspace_list";
    internal const string WorkspaceWriteName = "artcraft_workspace_write";
    internal const string WorkspaceReadName = "artcraft_workspace_read";

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private IConfigurationSection? ArtCraftOptionsSection
        => configuration?.GetSection(ModuleConfiguration.ModuleOptionsSection("artcraft"));

    private string MountRoot
    {
        get
        {
            var raw = ArtCraftOptionsSection?["WorkspaceMountRoot"];
            return string.IsNullOrWhiteSpace(raw)
                ? ArtCraftWorkspaceMount.DefaultMountRoot
                : raw.Trim().Replace('\\', '/').TrimEnd('/');
        }
    }

    private IMcpToolConnection StudioMcp(BrainId brainId, string studioId)
        => brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brainId, studioId));

    [McpServerTool(Name = StudiosListName), Description("List all ArtCraft creative studios hosted by IntoChat, their versions, supported file formats, WASM paths, and MCP readiness.")]
    public Task<CallToolResult> ListStudios(CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftTools>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stamped = StampNonGuest(StudiosListName);
            var section = ArtCraftOptionsSection;
            var hostEnabled = !bool.TryParse(section?["Host"], out var h) || h;
            var hasBaseUrl = !string.IsNullOrWhiteSpace(section?["BaseUrl"]);
            var items = ArtCraftCatalog.All
                .Select(d => new ArtCraftStudioSummary(
                    d.Id, d.Title, d.Subtitle, d.Category, d.WebReleaseVersion ?? string.Empty,
                    d.HasUpstreamMcp, hostEnabled && d.HasUpstreamMcp && (hasBaseUrl || !string.IsNullOrWhiteSpace(section?[$"Studios:{d.Studio}"])),
                    d.StaticWebPath, d.DefaultDocument, d.SupportedExtensions))
                .ToArray();
            return Task.FromResult(McpToolResults.Json(
                new ArtCraftStudiosListResult(stamped.Brain.Value, $"{MountRoot}/brains/{stamped.Brain.Value}/workspace", items),
                KernelMcpJsonContext.Default.ArtCraftStudiosListResult));
        });

    [McpServerTool(Name = ToolsListName), Description("Connect to an ArtCraft studio MCP engine (e.g. effectcraft, photocraft, vectorcraft, soundcraft, cadcraft, materialcraft, texturecraft, figcraft, filmcraft) and list its live MCP tools and JSON input schemas.")]
    public Task<CallToolResult> ListStudioTools(
        [Description("Studio identifier (e.g. effectcraft, photocraft, vectorcraft, soundcraft, cadcraft, materialcraft, texturecraft, figcraft, filmcraft).")] string studio,
        [Description("Optional case-insensitive substring filter on tool name or description.")] string? filter = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = StampNonGuest(ToolsListName);
            var normalizedStudio = StudioId.Parse(studio).Value;
            var toolSet = await StudioMcp(stamped.Brain, normalizedStudio).Tools(cancellationToken).ConfigureAwait(false);
            var filtered = string.IsNullOrWhiteSpace(filter)
                ? toolSet.Tools.ToArray()
                : toolSet.Tools.Where(t =>
                    t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    t.Description.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
            var payload = new ArtCraftStudioToolsResult(
                normalizedStudio, toolSet.Title, $"/artcraft/{normalizedStudio}", $"{MountRoot}/brains/{stamped.Brain.Value}/workspace", filtered);
            return McpToolResults.Json(payload, KernelMcpJsonContext.Default.ArtCraftStudioToolsResult);
        });

    [McpServerTool(Name = ToolCallName), Description("Invoke a headless ArtCraft studio MCP tool directly (0 Ino LLM tokens). Pass file paths inside the studio container under containerWorkspaceRoot (or stage/read files with artcraft_workspace_write / artcraft_workspace_read).")]
    public Task<CallToolResult> CallStudioTool(
        [Description("Studio identifier (e.g. effectcraft, photocraft, vectorcraft, soundcraft, cadcraft, materialcraft, texturecraft, figcraft, filmcraft).")] string studio,
        [Description("Tool name exposed by the studio (e.g. command_list, command_run, doc_new, doc_open, doc_save, doc_inspect, render_preview).")] string tool,
        [Description("JSON object string of arguments for the studio tool.")] string arguments = "{}",
        [Description("Optional workspace document path (e.g. /work/vfx/vortex.ecproj) to broadcast a live SSE reload event to open browser/mobile studio tabs.")] string? notifyDocumentPath = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = StampNonGuest(ToolCallName);
            var normalizedStudio = StudioId.Parse(studio).Value;
            var argsJson = string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments;
            var result = await StudioMcp(stamped.Brain, normalizedStudio).Run(tool, argsJson, cancellationToken).ConfigureAwait(false);
            PublishStudioNotificationIfSucceeded(stamped.Brain.Value, normalizedStudio, notifyDocumentPath, argsJson, result.IsError, result.Text);

            var payload = new ArtCraftToolCallResult(normalizedStudio, tool, result.IsError, result.Text, result.Blobs ?? []);
            var callResult = McpToolResults.Json(payload, KernelMcpJsonContext.Default.ArtCraftToolCallResult);
            if (result.IsError) { callResult.IsError = true; }
            return callResult;
        });

    private void PublishStudioNotificationIfSucceeded(string brain, string studioId, string? explicitPath, string argsJson, bool isError, string? resultText)
    {
        if (isError || notifier is null) { return; }
        var docPath = !string.IsNullOrWhiteSpace(explicitPath) ? explicitPath : TryExtractDocumentPath(argsJson, resultText);
        if (!string.IsNullOrWhiteSpace(docPath))
        {
            notifier.PublishDocumentUpdated(brain, studioId, ArtCraftWorkspaceMount.ToStoredPath(docPath));
        }
    }

    private static string? TryExtractDocumentPath(string argsJson, string? resultText)
        => TryFindPathProperty(argsJson) ?? TryFindPathProperty(resultText);

    private static string? TryFindPathProperty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) { return null; }
        var trimmed = json.TrimStart();
        if (!trimmed.StartsWith('{')) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return null; }
            foreach (var name in new[] { "outputPath", "out", "documentPath", "doc", "path", "file", "target" })
            {
                if (doc.RootElement.TryGetProperty(name, out var prop)
                    && prop.ValueKind == JsonValueKind.String
                    && prop.GetString() is { Length: > 0 } candidate
                    && !candidate.Contains("..", StringComparison.Ordinal))
                {
                    return candidate.Trim();
                }
            }
        }
        catch (JsonException) { return null; }
        return null;
    }
}
