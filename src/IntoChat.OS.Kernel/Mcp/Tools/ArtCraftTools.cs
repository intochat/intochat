using System.ComponentModel;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed class ArtCraftTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<ArtCraftTools> logger,
    ICapabilityBroker? broker = null,
    IOperationsQuery? operations = null,
    IOptions<ArtCraftModuleOptions>? artCraftOptions = null,
    IStudioDocumentNotifier? notifier = null,
    TimeProvider? timeProvider = null)
{
    private const long MaxReadBytes = 16 * 1024 * 1024;
    private const string WorkspaceNeuronType = "local-cloud";

    internal const string StudiosListName = "artcraft_studios_list";
    internal const string ToolsListName = "artcraft_tools_list";
    internal const string ToolCallName = "artcraft_tool_call";
    internal const string WorkspaceListName = "artcraft_workspace_list";
    internal const string WorkspaceWriteName = "artcraft_workspace_write";
    internal const string WorkspaceReadName = "artcraft_workspace_read";

    private readonly ILogger _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private Caller Stamp(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped))
        {
            throw new UnauthorizedAccessException($"A guest session cannot use {tool}.");
        }

        return stamped;
    }

    private ArtCraftModuleOptions Options => artCraftOptions?.Value ?? new ArtCraftModuleOptions();

    private string MountRoot => string.IsNullOrWhiteSpace(Options.WorkspaceMountRoot)
        ? ArtCraftWorkspaceMount.DefaultMountRoot
        : Options.WorkspaceMountRoot.Trim().Replace('\\', '/').TrimEnd('/');

    private IArtCraftStudio Studio(BrainId brainId)
        => brain.Get<IArtCraftStudio>(new NeuronId(brainId, "artcraft.studio", IArtCraftStudio.StudioKey));

    private IMcpToolConnection ToolConnection(BrainId brainId, string studioId)
        => brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brainId, studioId));

    [McpServerTool(Name = StudiosListName), Description("List all ArtCraft creative studios hosted by IntoChat.OS, their versions, supported file formats, WASM paths, and MCP readiness.")]
    public Task<CallToolResult> ListStudios(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ArtCraftTools>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stamped = Stamp(StudiosListName);
            var opts = Options;
            var containerWorkspaceRoot = $"{MountRoot}/brains/{stamped.Brain.Value}/workspace";
            var items = ArtCraftCatalog.All
                .Select(d => new ArtCraftStudioSummary(
                    d.Id,
                    d.Title,
                    d.Subtitle,
                    d.Category,
                    d.WebReleaseVersion ?? string.Empty,
                    d.HasUpstreamMcp,
                    opts.Host && d.HasUpstreamMcp && opts.ResolveMcpUrl(d.Studio) is not null,
                    d.StaticWebPath,
                    d.DefaultDocument,
                    d.SupportedExtensions))
                .ToArray();

            return Task.FromResult(McpToolResults.Json(
                new ArtCraftStudiosListResult(stamped.Brain.Value, containerWorkspaceRoot, items),
                KernelMcpJsonContext.Default.ArtCraftStudiosListResult));
        }, _logger);

    [McpServerTool(Name = ToolsListName), Description("Connect to an ArtCraft studio MCP engine (e.g. effectcraft, photocraft, vectorcraft, soundcraft, cadcraft, materialcraft, texturecraft, figcraft, filmcraft) and list its live MCP tools and JSON input schemas.")]
    public Task<CallToolResult> ListStudioTools(
        [Description("Studio identifier (e.g. effectcraft, photocraft, vectorcraft, soundcraft, cadcraft, materialcraft, texturecraft, figcraft, filmcraft).")] string studio,
        [Description("Optional case-insensitive substring filter on tool name or description.")] string? filter = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = Stamp(ToolsListName);
            var studioProxy = Studio(stamped.Brain);
            var session = await studioProxy.Open(studio, cancellationToken).ConfigureAwait(false);
            var tools = (await studioProxy.ListTools(session.App, filter, cancellationToken).ConfigureAwait(false)).ToArray();

            var containerWorkspaceRoot = $"{MountRoot}/brains/{stamped.Brain.Value}/workspace";
            var payload = new ArtCraftStudioToolsResult(
                session.App,
                session.Title,
                session.WebUrl,
                containerWorkspaceRoot,
                tools);
            return McpToolResults.Json(payload, KernelMcpJsonContext.Default.ArtCraftStudioToolsResult);
        }, _logger);

    [McpServerTool(Name = ToolCallName), Description("Invoke a headless ArtCraft studio MCP tool directly (0 Ino LLM tokens). Pass file paths inside the studio container under containerWorkspaceRoot (or stage/read files with artcraft_workspace_write / artcraft_workspace_read).")]
    public Task<CallToolResult> CallStudioTool(
        [Description("Studio identifier (e.g. effectcraft, photocraft, vectorcraft, soundcraft, cadcraft, materialcraft, texturecraft, figcraft, filmcraft).")] string studio,
        [Description("Tool name exposed by the studio (e.g. command_list, command_run, doc_new, doc_open, doc_save, doc_inspect, render_preview).")] string tool,
        [Description("JSON object string of arguments for the studio tool.")] string arguments = "{}",
        [Description("Optional workspace document path (e.g. /work/vfx/vortex.ecproj) to broadcast a live SSE reload event to open browser/mobile studio tabs.")] string? notifyDocumentPath = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = Stamp(ToolCallName);
            var normalizedStudio = StudioId.Parse(studio).Value;
            var argsJson = string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments;
            var result = await Studio(stamped.Brain).RunTool(normalizedStudio, tool, argsJson, cancellationToken).ConfigureAwait(false);

            if (!result.IsError && !string.IsNullOrWhiteSpace(notifyDocumentPath))
            {
                var stored = ArtCraftWorkspaceMount.ToStoredPath(notifyDocumentPath);
                notifier?.PublishDocumentUpdated(stamped.Brain.Value, normalizedStudio, stored);
            }

            var payload = new ArtCraftToolCallResult(
                normalizedStudio,
                tool,
                result.IsError,
                result.Text,
                result.Blobs ?? []);
            var callResult = McpToolResults.Json(payload, KernelMcpJsonContext.Default.ArtCraftToolCallResult);
            if (result.IsError)
            {
                callResult.IsError = true;
            }

            return callResult;
        }, _logger);

    [McpServerTool(Name = WorkspaceListName), Description("List files and folders in the brain's ArtCraft workspace, returning both stored (/work/...) and container (/workspaces/brains/{brain}/workspace/...) paths.")]
    public Task<CallToolResult> ListWorkspace(
        [Description("Optional workspace-relative folder path (empty or /work for the workspace root).")] string folder = "",
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = Stamp(WorkspaceListName);
            var storage = await ResolveWorkspaceStorageAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
            var relativeFolder = NormalizeOptionalFolder(folder);
            var storedFolder = relativeFolder.Length == 0 ? "/work" : $"/work/{relativeFolder}";
            var target = await WalkAsync(storage, relativeFolder, cancellationToken).ConfigureAwait(false);
            if (target is null)
            {
                throw new DirectoryNotFoundException($"Workspace folder '{storedFolder}' was not found.");
            }

            if (target.Kind != ItemKind.Folder)
            {
                throw new ArgumentException($"Workspace path '{storedFolder}' is a file, not a folder.", nameof(folder));
            }

            var children = await ListAllChildrenAsync(storage, target.Id, cancellationToken).ConfigureAwait(false);
            var entries = children
                .Select(item =>
                {
                    var rel = relativeFolder.Length == 0 ? item.Name : $"{relativeFolder}/{item.Name}";
                    var isFolder = item.Kind == ItemKind.Folder;
                    var container = isFolder
                        ? $"{MountRoot}/brains/{stamped.Brain.Value}/workspace/{rel}"
                        : ArtCraftWorkspaceMount.ToContainerPath(stamped.Brain, rel, MountRoot);
                    return new ArtCraftWorkspaceEntry(
                        item.Name,
                        isFolder ? "folder" : "file",
                        $"/work/{rel}",
                        container,
                        item.Size,
                        item.Modified);
                })
                .ToArray();

            return McpToolResults.Json(new ArtCraftWorkspaceListResult(
                stamped.Brain.Value,
                relativeFolder.Length == 0 ? "/work" : $"/work/{relativeFolder}",
                $"{MountRoot}/brains/{stamped.Brain.Value}/workspace" + (relativeFolder.Length == 0 ? string.Empty : $"/{relativeFolder}"),
                entries), KernelMcpJsonContext.Default.ArtCraftWorkspaceListResult);
        }, _logger);

    [McpServerTool(Name = WorkspaceWriteName), Description("Write a binary (base64) or UTF-8 text file into the brain's ArtCraft workspace (auto-creating parent folders and streaming directly to storage without the 1 MiB grain-call cap) and notify open browser/mobile studio tabs.")]
    public Task<CallToolResult> WriteWorkspaceFile(
        [Description("Workspace file path (e.g. vfx/vortex.png or /work/audio/swallow.wav).")] string path,
        [Description("Base64-encoded binary payload (mutually exclusive with utf8Text).")] string? base64Content = null,
        [Description("UTF-8 text payload (mutually exclusive with base64Content).")] string? utf8Text = null,
        [Description("Optional studio id to notify for live browser/mobile reload (inferred from file extension when omitted).")] string? studio = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = Stamp(WorkspaceWriteName);
            if ((base64Content is null) == (utf8Text is null))
            {
                throw new ArgumentException("Provide exactly one of base64Content or utf8Text.");
            }

            byte[] bytes = base64Content is not null
                ? Convert.FromBase64String(base64Content)
                : Encoding.UTF8.GetBytes(utf8Text!);

            var relative = ArtCraftWorkspaceMount.NormalizeRelativePath(path);
            var storage = await ResolveWorkspaceStorageAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
            var slash = relative.LastIndexOf('/');
            var (folderPath, fileName) = slash < 0 ? (string.Empty, relative) : (relative[..slash], relative[(slash + 1)..]);
            var parentFolder = await EnsureFolderAsync(storage, folderPath, cancellationToken).ConfigureAwait(false);

            if (await FindChildAsync(storage, parentFolder.Id, fileName, cancellationToken).ConfigureAwait(false) is { Kind: ItemKind.Folder })
            {
                throw new ArgumentException($"'{path}' already exists as a folder.", nameof(path));
            }

            var plan = WritePlan.WriteFile(parentFolder.Id, fileName, ReadOnlyMemory<byte>.Empty, ConflictPolicy.Overwrite) with { Inline = null };
            await using (var writer = await storage.OpenWrite(plan, cancellationToken).ConfigureAwait(false))
            {
                await writer.Content.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                _ = await writer.Commit(cancellationToken).ConfigureAwait(false);
            }

            var storedPath = ArtCraftWorkspaceMount.ToStoredPath(relative);
            var containerPath = ArtCraftWorkspaceMount.ToContainerPath(stamped.Brain, relative, MountRoot);
            var resolvedStudio = !string.IsNullOrWhiteSpace(studio)
                ? StudioId.Parse(studio).Value
                : ArtCraftCatalog.FindByExtension(relative)?.Id;

            if (!string.IsNullOrWhiteSpace(resolvedStudio) && !string.Equals(resolvedStudio, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase))
            {
                notifier?.PublishDocumentUpdated(stamped.Brain.Value, resolvedStudio, storedPath);
            }

            var studioWebUrl = !string.IsNullOrWhiteSpace(resolvedStudio)
                ? $"/artcraft/{resolvedStudio}/?doc={Uri.EscapeDataString(storedPath)}"
                : null;

            return McpToolResults.Json(new ArtCraftWorkspaceWriteResult(
                storedPath,
                containerPath,
                bytes.LongLength,
                resolvedStudio,
                studioWebUrl), KernelMcpJsonContext.Default.ArtCraftWorkspaceWriteResult);
        }, _logger);

    [McpServerTool(Name = WorkspaceReadName), Description("Read a binary (base64) or UTF-8 text file produced by an ArtCraft studio from the brain's workspace (up to 16 MiB).")]
    public Task<CallToolResult> ReadWorkspaceFile(
        [Description("Workspace file path (e.g. vfx/vortex.png or /work/audio/swallow.wav).")] string path,
        [Description("When true (default), returns base64Content; when false, decodes and returns utf8Text.")] bool asBase64 = true,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<ArtCraftTools>(async () =>
        {
            var stamped = Stamp(WorkspaceReadName);
            var relative = ArtCraftWorkspaceMount.NormalizeRelativePath(path);
            var storage = await ResolveWorkspaceStorageAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
            if (await WalkAsync(storage, relative, cancellationToken).ConfigureAwait(false) is not { Kind: ItemKind.File } item)
            {
                throw new FileNotFoundException($"Workspace file '/work/{relative}' was not found.");
            }

            var content = await storage.Read(item.Id, new ByteRange(0, MaxReadBytes + 1), cancellationToken).ConfigureAwait(false);
            var truncated = (item.Size is > MaxReadBytes) || content.Bytes.Length > MaxReadBytes;
            var bytes = content.Bytes.Length > MaxReadBytes
                ? content.Bytes.Slice(0, (int)MaxReadBytes).ToArray()
                : content.Bytes.ToArray();
            var storedPath = ArtCraftWorkspaceMount.ToStoredPath(relative);
            var containerPath = ArtCraftWorkspaceMount.ToContainerPath(stamped.Brain, relative, MountRoot);

            return McpToolResults.Json(new ArtCraftWorkspaceReadResult(
                storedPath,
                containerPath,
                bytes.LongLength,
                asBase64 ? Convert.ToBase64String(bytes) : null,
                asBase64 ? null : Encoding.UTF8.GetString(bytes),
                truncated), KernelMcpJsonContext.Default.ArtCraftWorkspaceReadResult);
        }, _logger);

    private async Task<IStorage> ResolveWorkspaceStorageAsync(BrainId brainId, CancellationToken ct)
    {
        if (broker is null)
        {
            throw new InvalidOperationException("Workspace capability broker is not configured.");
        }

        var key = new NeuronId(brainId, WorkspaceNeuronType, "main").ToString();
        var connections = await broker.ResolveAll<IStorage>(brainId, ct).ConfigureAwait(false);
        return connections.FirstOrDefault(c => string.Equals(c.ConnectionKey, key, StringComparison.Ordinal))?.Capability
            ?? throw new InvalidOperationException("This brain's workspace storage is not available.");
    }

    private static string NormalizeOptionalFolder(string? rawFolder)
    {
        if (string.IsNullOrWhiteSpace(rawFolder))
        {
            return string.Empty;
        }

        var text = rawFolder.Trim().Replace('\\', '/').Trim('/');
        if (text.Length == 0 || string.Equals(text, "work", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        if (text.StartsWith("work/", StringComparison.OrdinalIgnoreCase))
        {
            text = text["work/".Length..].Trim('/');
            if (text.Length == 0)
            {
                return string.Empty;
            }
        }
        else
        {
            var first = text.Split('/', 2)[0];
            if (first is "local" or "drive" or "workspaces")
            {
                throw new ArgumentException($"'/{first}' is not a valid workspace folder path.", nameof(rawFolder));
            }
        }

        return SafeRelativePath.Parse(text).Value;
    }

    private async Task<Item> EnsureFolderAsync(IStorage storage, string folderPath, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        if (roots.Count == 0)
        {
            throw new InvalidOperationException("Workspace storage has no root folder.");
        }

        var current = roots[0];
        if (string.IsNullOrEmpty(folderPath))
        {
            return current;
        }

        foreach (var segment in folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (await FindChildAsync(storage, current.Id, segment, ct).ConfigureAwait(false) is { } existing)
            {
                if (existing.Kind != ItemKind.Folder)
                {
                    throw new InvalidOperationException($"Workspace path segment '{segment}' is a file, not a folder.");
                }

                current = existing;
                continue;
            }

            var opId = await storage.Write(WritePlan.CreateFolder(current.Id, segment, ConflictPolicy.Fail), ct).ConfigureAwait(false);
            if (operations is not null)
            {
                var completed = await OperationWait.For(operations, opId, ct).ConfigureAwait(false);
                if (completed.Result is OperationResult.Failed failed)
                {
                    throw new InvalidOperationException($"Failed to create workspace folder '{segment}': {failed.Message}");
                }
            }

            var created = await FindChildAsync(storage, current.Id, segment, ct).ConfigureAwait(false);
            if (created is not { Kind: ItemKind.Folder } && operations is null)
            {
                for (var attempt = 0; attempt < 5 && created is not { Kind: ItemKind.Folder }; attempt++)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), _timeProvider, ct).ConfigureAwait(false);
                    created = await FindChildAsync(storage, current.Id, segment, ct).ConfigureAwait(false);
                }
            }

            current = created is { Kind: ItemKind.Folder }
                ? created
                : throw new InvalidOperationException($"Workspace folder '{segment}' did not appear after creation.");
        }

        return current;
    }

    private static async Task<Item?> WalkAsync(IStorage storage, string relative, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        if (roots.Count == 0)
        {
            return null;
        }

        var current = roots[0];
        if (string.IsNullOrEmpty(relative))
        {
            return current;
        }

        foreach (var segment in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Kind != ItemKind.Folder)
            {
                return null;
            }

            if (await FindChildAsync(storage, current.Id, segment, ct).ConfigureAwait(false) is not { } next)
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    private static async Task<Item?> FindChildAsync(IStorage storage, ItemId folder, string name, CancellationToken ct)
    {
        try
        {
            var all = await ListAllChildrenAsync(storage, folder, ct).ConfigureAwait(false);
            return all.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        catch (NotFound)
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<Item>> ListAllChildrenAsync(IStorage storage, ItemId folder, CancellationToken ct)
    {
        var items = new List<Item>();
        string? cursor = null;
        do
        {
            var page = await storage.List(folder, new ListQuery(Cursor: cursor, PageSize: 200), ct).ConfigureAwait(false);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null && items.Count < 10_000);
        return items;
    }
}

internal sealed record ArtCraftStudiosListResult(
    string BrainId,
    string ContainerWorkspaceRoot,
    ArtCraftStudioSummary[] Studios);

internal sealed record ArtCraftStudioSummary(
    string Id,
    string Title,
    string Subtitle,
    string Category,
    string Version,
    bool HasUpstreamMcp,
    bool McpConfigured,
    string WebPath,
    string DefaultDocument,
    IReadOnlyList<string> SupportedExtensions);

internal sealed record ArtCraftStudioToolsResult(
    string Studio,
    string Title,
    string? WebUrl,
    string ContainerWorkspaceRoot,
    ToolDescriptor[] Tools);

internal sealed record ArtCraftToolCallResult(
    string Studio,
    string Tool,
    bool IsError,
    string Text,
    ToolBlob[] Blobs);

internal sealed record ArtCraftWorkspaceListResult(
    string BrainId,
    string StoredFolder,
    string ContainerFolder,
    ArtCraftWorkspaceEntry[] Entries);

internal sealed record ArtCraftWorkspaceEntry(
    string Name,
    string Kind,
    string StoredPath,
    string ContainerPath,
    long? Size,
    DateTimeOffset? Modified);

internal sealed record ArtCraftWorkspaceWriteResult(
    string StoredPath,
    string ContainerPath,
    long ByteLength,
    string? StudioId,
    string? StudioWebUrl);

internal sealed record ArtCraftWorkspaceReadResult(
    string StoredPath,
    string ContainerPath,
    long ByteLength,
    string? Base64Content,
    string? Utf8Text,
    bool Truncated = false);
