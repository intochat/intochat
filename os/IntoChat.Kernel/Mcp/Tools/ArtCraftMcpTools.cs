using System.ComponentModel;
using System.Text;
using ArtCraft.Software.Suite;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Tools;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.Kernel.Mcp.Tools;

[McpServerToolType]
internal sealed partial class ArtCraftMcpTools(
    INeuronProxies brain,
    McpCaller caller,
    IStorageMounts storageMounts,
    IOptions<ArtCraftOptions> artCraftOptions,
    ILogger<ArtCraftMcpTools> logger) : KernelToolBase(caller, logger)
{
    private const long MaxReadBytes = 16 * 1024 * 1024;

    internal const string StudiosListName = "artcraft_studios_list";
    internal const string ToolsListName = "artcraft_tools_list";
    internal const string ToolCallName = "artcraft_tool_call";
    internal const string WorkspaceListName = "artcraft_workspace_list";
    internal const string WorkspaceWriteName = "artcraft_workspace_write";
    internal const string WorkspaceReadName = "artcraft_workspace_read";

    private ArtCraftOptions Options => artCraftOptions.Value;

    private string MountRoot => string.IsNullOrWhiteSpace(Options.WorkspaceMountRoot)
        ? ArtCraftKernelCatalog.DefaultMountRoot
        : Options.WorkspaceMountRoot.Trim().Replace('\\', '/').TrimEnd('/');

    private IMcpToolConnection ToolConnection(BrainId brainId, string studioId)
        => brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brainId, studioId));

    private async Task<IMcpToolConnection> EnsureConnectedAsync(
        BrainId brainId,
        ArtCraftStudioDescriptor desc,
        string mcpUrl,
        CancellationToken ct)
    {
        var conn = ToolConnection(brainId, desc.Id);
        if (await conn.ReadState(ct).ConfigureAwait(false) is not { Connected: true } state
            || !string.Equals(state.Url, mcpUrl, StringComparison.Ordinal))
        {
            _ = await conn.ConnectServer(
                new McpConnectionConfig(mcpUrl, desc.Title, ConfirmationMode: McpConfirmationMode.None),
                ct).ConfigureAwait(false);
        }

        return conn;
    }

    [McpServerTool(Name = StudiosListName), Description("List all 18 ArtCraft creative studios hosted by IntoChat OS, their local WASM readiness, upstream MCP status, web paths, and supported file extensions.")]
    public Task<CallToolResult> ListStudios(CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftMcpTools>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stamped = StampNonGuest(StudiosListName);
            var opts = Options;
            var containerWorkspaceRoot = ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, string.Empty, MountRoot);
            var studios = ArtCraftKernelCatalog.All
                .Select(d => new ArtCraftStudioSummary(
                    d.Id,
                    d.Title,
                    d.Subtitle,
                    d.Category,
                    ArtCraftKernelCatalog.ResolveStudioWebDir(d.Id) is not null,
                    d.HasUpstreamMcp,
                    opts.ResolveMcpUrl(d.Id) is not null,
                    $"/artcraft/{d.Id}/",
                    d.DefaultTool,
                    d.SupportedExtensions))
                .ToArray();

            return Task.FromResult(McpToolResults.Json(
                new ArtCraftStudiosListResult(stamped.Brain.Value, containerWorkspaceRoot, studios),
                KernelMcpJsonContext.Default.ArtCraftStudiosListResult));
        });

    [McpServerTool(Name = ToolsListName), Description("Connect to an ArtCraft studio MCP engine (e.g. figcraft, effectcraft, gridcraft, photocraft, filmcraft) and list its live MCP tools and JSON input schemas.")]
    public Task<CallToolResult> ListStudioTools(
        [Description("Studio identifier (e.g. figcraft, effectcraft, gridcraft, photocraft, filmcraft).")] string studio,
        [Description("Optional case-insensitive substring filter on tool name or description.")] string? filter = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftMcpTools>(async () =>
        {
            var stamped = StampNonGuest(ToolsListName);
            var desc = ArtCraftKernelCatalog.Find(studio)
                ?? throw new KeyNotFoundException($"ArtCraft studio '{studio}' was not found.");
            var containerWorkspaceRoot = ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, string.Empty, MountRoot);

            ToolDescriptor[] tools;
            if (Options.ResolveMcpUrl(desc.Id) is { } mcpUrl)
            {
                var conn = await EnsureConnectedAsync(stamped.Brain, desc, mcpUrl, cancellationToken).ConfigureAwait(false);
                var toolSet = await conn.Tools(cancellationToken).ConfigureAwait(false);
                tools = toolSet.Tools;
            }
            else
            {
                tools =
                [
                    new ToolDescriptor(desc.DefaultTool, desc.DefaultTool, $"Default {desc.Title} tool.", "{\"type\":\"object\"}", false),
                    new ToolDescriptor("command_run", "command_run", $"Run a {desc.Title} command.", "{\"type\":\"object\"}", false),
                    new ToolDescriptor("doc_open", "doc_open", "Open a workspace document.", "{\"type\":\"object\"}", false),
                    new ToolDescriptor("doc_save", "doc_save", "Save the active workspace document.", "{\"type\":\"object\"}", false),
                    new ToolDescriptor("doc_inspect", "doc_inspect", "Inspect the active document.", "{\"type\":\"object\"}", true),
                ];
            }

            if (!string.IsNullOrWhiteSpace(filter))
            {
                var term = filter.Trim();
                tools =
                [
                    .. tools.Where(t =>
                        t.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || t.Description.Contains(term, StringComparison.OrdinalIgnoreCase)),
                ];
            }

            return McpToolResults.Json(
                new ArtCraftStudioToolsResult(desc.Id, desc.Title, $"/artcraft/{desc.Id}/", containerWorkspaceRoot, tools),
                KernelMcpJsonContext.Default.ArtCraftStudioToolsResult);
        });

    [McpServerTool(Name = ToolCallName), Description("Invoke an ArtCraft studio MCP tool directly (proxies live upstream FigCraft/EffectCraft/GridCraft MCP engines, or falls back to WebView2/embedded codecs).")]
    public Task<CallToolResult> CallStudioTool(
        [Description("Studio identifier (e.g. figcraft, effectcraft, gridcraft, photocraft, filmcraft).")] string studio,
        [Description("Tool name exposed by the studio (e.g. list_commands, run_command, batch, create_node, set_properties, inspect_document, screenshot, export, open_file, save_file).")] string tool,
        [Description("JSON object string of arguments for the tool.")] string arguments = "{}",
        [Description("Optional workspace document path to notify open studio viewports after edit.")] string? notifyDocumentPath = null,
        [Description("Optional workspace-relative document path alias (used for offline codec fallback).")] string? documentPath = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftMcpTools>(async () =>
        {
            var stamped = StampNonGuest(ToolCallName);
            var desc = ArtCraftKernelCatalog.Find(studio)
                ?? throw new KeyNotFoundException($"ArtCraft studio '{studio}' was not found.");
            var argsJson = string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments;

            if (Options.ResolveMcpUrl(desc.Id) is { } mcpUrl)
            {
                var conn = await EnsureConnectedAsync(stamped.Brain, desc, mcpUrl, cancellationToken).ConfigureAwait(false);
                ToolResult result;
                try
                {
                    result = await conn.Run(tool, argsJson, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
                {
                    _ = await conn.ConnectServer(
                        new McpConnectionConfig(mcpUrl, desc.Title, ConfirmationMode: McpConfirmationMode.None),
                        cancellationToken).ConfigureAwait(false);
                    result = await conn.Run(tool, argsJson, cancellationToken).ConfigureAwait(false);
                }

                var docPath = notifyDocumentPath ?? documentPath;
                if (!result.IsError && !string.IsNullOrWhiteSpace(docPath))
                {
                    var rel = ArtCraftKernelCatalog.NormalizeRelativePath(docPath);
                    if (!string.IsNullOrEmpty(rel))
                    {
                        await TryNotifyViewportAsync(stamped.Brain, desc.Id, rel, cancellationToken).ConfigureAwait(false);
                    }
                }

                return McpToolResults.Json(
                    new ArtCraftToolCallResult(desc.Id, tool, result.IsError, result.Text, result.Blobs ?? []),
                    KernelMcpJsonContext.Default.ArtCraftToolCallResult);
            }

            var fallbackRel = ArtCraftKernelCatalog.NormalizeRelativePath(notifyDocumentPath ?? documentPath ?? $"{desc.Id}{desc.SupportedExtensions[0]}");
            var docRef = new StorageRef(new StorageUri($"storage://{stamped.Brain.Value}/{fallbackRel}"));
            var neuron = brain.Get<IArtCraftStudio>(new NeuronId(stamped.Brain, IArtCraftStudio.TypeName, $"{stamped.Brain.Value}/{desc.Id}"));
            var localResult = await neuron.InvokeToolAsync(tool, docRef, argsJson, cancellationToken).ConfigureAwait(false);

            return McpToolResults.Json(
                new ArtCraftToolCallResult(localResult.StudioId, localResult.Tool, !localResult.Succeeded, localResult.PayloadJson, []),
                KernelMcpJsonContext.Default.ArtCraftToolCallResult);
        });

    [McpServerTool(Name = WorkspaceListName), Description("List files and folders in the authenticated brain's ArtCraft workspace, returning both stored (/work/...) and container (/workspaces/brains/{brain}/workspace/...) paths.")]
    public Task<CallToolResult> ListWorkspace(
        [Description("Optional workspace-relative folder path (empty or /work for workspace root).")] string folder = "",
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftMcpTools>(async () =>
        {
            var stamped = StampNonGuest(WorkspaceListName);
            var relFolder = ArtCraftKernelCatalog.NormalizeRelativePath(folder);
            var storedFolder = ArtCraftKernelCatalog.ToStoredPath(relFolder);
            var containerFolder = ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, relFolder, MountRoot);
            var entriesByName = new Dictionary<string, ArtCraftWorkspaceEntry>(StringComparer.OrdinalIgnoreCase);

            var hostDir = ArtCraftKernelCatalog.TryResolveHostMirrorPath(Options.HostWorkspaceRoot, stamped.Brain, relFolder);
            if (!string.IsNullOrEmpty(hostDir) && Directory.Exists(hostDir))
            {
                foreach (var dirPath in Directory.EnumerateDirectories(hostDir))
                {
                    var name = Path.GetFileName(dirPath);
                    var rel = string.IsNullOrEmpty(relFolder) ? name : $"{relFolder}/{name}";
                    entriesByName[name] = new ArtCraftWorkspaceEntry(
                        name,
                        "folder",
                        ArtCraftKernelCatalog.ToStoredPath(rel),
                        ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, rel, MountRoot),
                        null,
                        Directory.GetLastWriteTimeUtc(dirPath));
                }

                foreach (var filePath in Directory.EnumerateFiles(hostDir))
                {
                    var info = new FileInfo(filePath);
                    var rel = string.IsNullOrEmpty(relFolder) ? info.Name : $"{relFolder}/{info.Name}";
                    entriesByName[info.Name] = new ArtCraftWorkspaceEntry(
                        info.Name,
                        "file",
                        ArtCraftKernelCatalog.ToStoredPath(rel),
                        ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, rel, MountRoot),
                        info.Length,
                        info.LastWriteTimeUtc);
                }
            }

            var storage = await storageMounts.TryGetWorkspaceAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
            if (storage is not null)
            {
                var roots = await storage.Roots(cancellationToken).ConfigureAwait(false);
                if (roots.Count > 0)
                {
                    var target = string.IsNullOrEmpty(relFolder)
                        ? roots[0]
                        : await storage.ResolvePath(relFolder, cancellationToken).ConfigureAwait(false);
                    if (target is { Kind: ItemKind.Folder })
                    {
                        var page = await storage.List(target.Id, new ListQuery(PageSize: 200), cancellationToken).ConfigureAwait(false);
                        foreach (var i in page.Items)
                        {
                            if (entriesByName.ContainsKey(i.Name)) { continue; }
                            var rel = string.IsNullOrEmpty(relFolder) ? i.Name : $"{relFolder}/{i.Name}";
                            entriesByName[i.Name] = new ArtCraftWorkspaceEntry(
                                i.Name,
                                i.Kind == ItemKind.Folder ? "folder" : "file",
                                ArtCraftKernelCatalog.ToStoredPath(rel),
                                ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, rel, MountRoot),
                                i.Size,
                                i.Modified);
                        }
                    }
                }
            }

            var entries = entriesByName.Values.OrderBy(static e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            return McpToolResults.Json(
                new ArtCraftWorkspaceListResult(stamped.Brain.Value, storedFolder, containerFolder, entries),
                KernelMcpJsonContext.Default.ArtCraftWorkspaceListResult);
        });

    [McpServerTool(Name = WorkspaceWriteName), Description("Write a binary (base64) or UTF-8 text file into the brain's ArtCraft workspace (auto-creating parent folders and mirroring to the container mount) and notify open studio viewports.")]
    public Task<CallToolResult> WriteWorkspaceFile(
        [Description("Workspace-relative file path (e.g. design/intochat-ui-kit.figcraft or q4_sales.csv).")] string path,
        [Description("Base64-encoded binary payload (mutually exclusive with utf8Text).")] string? base64Content = null,
        [Description("UTF-8 text payload (mutually exclusive with base64Content).")] string? utf8Text = null,
        [Description("Optional studio id to notify (inferred from extension when omitted).")] string? studio = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftMcpTools>(async () =>
        {
            var stamped = StampNonGuest(WorkspaceWriteName);
            if ((base64Content is null) == (utf8Text is null))
            {
                throw new ArgumentException("Provide exactly one of base64Content or utf8Text.");
            }

            var bytes = base64Content is not null
                ? Convert.FromBase64String(base64Content)
                : Encoding.UTF8.GetBytes(utf8Text!);

            var rel = ArtCraftKernelCatalog.NormalizeRelativePath(path);
            if (string.IsNullOrEmpty(rel))
            {
                throw new ArgumentException("The path names no file.", nameof(path));
            }

            var wroteAny = false;
            var hostPath = ArtCraftKernelCatalog.TryResolveHostMirrorPath(Options.HostWorkspaceRoot, stamped.Brain, rel);
            if (!string.IsNullOrEmpty(hostPath))
            {
                var parentDir = Path.GetDirectoryName(hostPath);
                if (!string.IsNullOrEmpty(parentDir))
                {
                    _ = Directory.CreateDirectory(parentDir);
                }

                await File.WriteAllBytesAsync(hostPath, bytes, cancellationToken).ConfigureAwait(false);
                wroteAny = true;
            }

            var storage = await storageMounts.TryGetWorkspaceAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
            if (storage is not null)
            {
                var roots = await storage.Roots(cancellationToken).ConfigureAwait(false);
                if (roots.Count > 0)
                {
                    var slash = rel.LastIndexOf('/');
                    var (folderPath, fileName) = slash < 0 ? (string.Empty, rel) : (rel[..slash], rel[(slash + 1)..]);
                    var parentId = await EnsureStorageFolderAsync(storage, roots[0].Id, folderPath, cancellationToken).ConfigureAwait(false);
                    _ = await storage.Write(WritePlan.WriteFile(parentId, fileName, bytes, ConflictPolicy.Overwrite), cancellationToken).ConfigureAwait(false);
                    wroteAny = true;
                }
            }

            if (!wroteAny)
            {
                throw new InvalidOperationException("Workspace storage is not mounted and HostWorkspaceRoot is not configured.");
            }

            var storedPath = ArtCraftKernelCatalog.ToStoredPath(rel);
            var containerPath = ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, rel, MountRoot);
            var resolvedStudio = !string.IsNullOrWhiteSpace(studio)
                ? ArtCraftKernelCatalog.Find(studio)?.Id
                : ArtCraftKernelCatalog.FindByExtension(rel)?.Id;
            if (!string.IsNullOrWhiteSpace(resolvedStudio))
            {
                await TryNotifyViewportAsync(stamped.Brain, resolvedStudio, rel, cancellationToken).ConfigureAwait(false);
            }

            return McpToolResults.Json(
                new ArtCraftWorkspaceWriteResult(
                    storedPath,
                    containerPath,
                    bytes.LongLength,
                    resolvedStudio,
                    resolvedStudio is not null ? $"/artcraft/{resolvedStudio}/?doc={Uri.EscapeDataString(storedPath)}" : null),
                KernelMcpJsonContext.Default.ArtCraftWorkspaceWriteResult);
        });

    [McpServerTool(Name = WorkspaceReadName), Description("Read a binary (base64) or UTF-8 text file from the brain's ArtCraft workspace (up to 16 MiB).")]
    public Task<CallToolResult> ReadWorkspaceFile(
        [Description("Workspace-relative file path (e.g. design/intochat-ui-kit.figcraft or q4_sales.csv).")] string path,
        [Description("When true (default), returns base64Content; when false, returns utf8Text.")] bool asBase64 = true,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftMcpTools>(async () =>
        {
            var stamped = StampNonGuest(WorkspaceReadName);
            var rel = ArtCraftKernelCatalog.NormalizeRelativePath(path);
            if (string.IsNullOrEmpty(rel))
            {
                throw new ArgumentException("The path names no file.", nameof(path));
            }

            byte[]? bytes = null;
            var hostPath = ArtCraftKernelCatalog.TryResolveHostMirrorPath(Options.HostWorkspaceRoot, stamped.Brain, rel);
            if (!string.IsNullOrEmpty(hostPath) && File.Exists(hostPath))
            {
                var info = new FileInfo(hostPath);
                if (info.Length > MaxReadBytes)
                {
                    throw new InvalidOperationException($"Workspace file '/work/{rel}' exceeds the {MaxReadBytes} byte limit.");
                }

                bytes = await File.ReadAllBytesAsync(hostPath, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var storage = await storageMounts.TryGetWorkspaceAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
                if (storage is not null)
                {
                    var item = await storage.ResolvePath(rel, cancellationToken).ConfigureAwait(false);
                    if (item is { Kind: ItemKind.File })
                    {
                        var content = await storage.Read(item.Id, new ByteRange(0, MaxReadBytes), cancellationToken).ConfigureAwait(false);
                        bytes = content.Bytes.ToArray();
                    }
                }
            }

            if (bytes is null)
            {
                throw new FileNotFoundException($"Workspace file '/work/{rel}' was not found.");
            }

            var storedPath = ArtCraftKernelCatalog.ToStoredPath(rel);
            var containerPath = ArtCraftKernelCatalog.ToContainerPath(stamped.Brain, rel, MountRoot);
            return McpToolResults.Json(
                new ArtCraftWorkspaceReadResult(
                    storedPath,
                    containerPath,
                    bytes.LongLength,
                    asBase64 ? Convert.ToBase64String(bytes) : null,
                    asBase64 ? null : Encoding.UTF8.GetString(bytes)),
                KernelMcpJsonContext.Default.ArtCraftWorkspaceReadResult);
        });

    private async Task TryNotifyViewportAsync(BrainId brainId, string studioId, string relativePath, CancellationToken ct)
    {
        try
        {
            var bridge = brain.Get<IWebViewBridge>(new NeuronId(brainId, IWebViewBridge.TypeName, IWebViewBridge.DefaultKey));
            await bridge.NotifyDocumentUpdatedAsync(studioId, new StorageRef(new StorageUri($"storage://{brainId.Value}/{relativePath}")), ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Viewport live-reload bridge is optional in headless / MCP-only sessions.
        }
    }

    private static async Task<ItemId> EnsureStorageFolderAsync(IStorage storage, ItemId rootId, string folderPath, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(folderPath))
        {
            return rootId;
        }

        var currentId = rootId;
        foreach (var segment in folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var page = await storage.List(currentId, new ListQuery(PageSize: 200), ct).ConfigureAwait(false);
            var existing = page.Items.FirstOrDefault(i => string.Equals(i.Name, segment, StringComparison.OrdinalIgnoreCase));
            if (existing is { Kind: ItemKind.Folder })
            {
                currentId = existing.Id;
                continue;
            }

            _ = await storage.Write(WritePlan.CreateFolder(currentId, segment, ConflictPolicy.Overwrite), ct).ConfigureAwait(false);
            var refreshed = await storage.List(currentId, new ListQuery(PageSize: 200), ct).ConfigureAwait(false);
            var created = refreshed.Items.FirstOrDefault(i => i.Kind == ItemKind.Folder && string.Equals(i.Name, segment, StringComparison.OrdinalIgnoreCase));
            if (created is null)
            {
                return currentId;
            }

            currentId = created.Id;
        }

        return currentId;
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
    bool WasmInstalled,
    bool HasUpstreamMcp,
    bool McpConfigured,
    string WebPath,
    string DefaultTool,
    string[] SupportedExtensions);

internal sealed record ArtCraftStudioToolsResult(
    string Studio,
    string Title,
    string WebPath,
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
    string? Utf8Text);
