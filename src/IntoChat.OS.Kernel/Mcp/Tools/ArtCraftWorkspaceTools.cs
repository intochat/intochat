using System.ComponentModel;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

internal sealed partial class ArtCraftTools
{
    private const long MaxReadBytes = 16 * 1024 * 1024;
    private const string WorkspaceNeuronType = "local-cloud";

    [McpServerTool(Name = WorkspaceListName), Description("List files and folders in the brain's ArtCraft workspace, returning both stored (/work/...) and container (/workspaces/brains/{brain}/workspace/...) paths.")]
    public Task<CallToolResult> ListWorkspace(
        [Description("Optional workspace-relative folder path (empty or /work for the workspace root).")] string folder = "",
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftTools>(() => ListWorkspaceCoreAsync(folder, cancellationToken));

    [McpServerTool(Name = WorkspaceWriteName), Description("Write a binary (base64) or UTF-8 text file into the brain's ArtCraft workspace (auto-creating parent folders and streaming directly to storage without the 1 MiB grain-call cap) and notify open browser/mobile studio tabs.")]
    public Task<CallToolResult> WriteWorkspaceFile(
        [Description("Workspace file path (e.g. vfx/vortex.png or /work/audio/swallow.wav).")] string path,
        [Description("Base64-encoded binary payload (mutually exclusive with utf8Text).")] string? base64Content = null,
        [Description("UTF-8 text payload (mutually exclusive with base64Content).")] string? utf8Text = null,
        [Description("Optional studio id to notify for live browser/mobile reload (inferred from file extension when omitted).")] string? studio = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftTools>(() => WriteWorkspaceCoreAsync(path, base64Content, utf8Text, studio, cancellationToken));

    [McpServerTool(Name = WorkspaceReadName), Description("Read a binary (base64) or UTF-8 text file produced by an ArtCraft studio from the brain's workspace (up to 16 MiB).")]
    public Task<CallToolResult> ReadWorkspaceFile(
        [Description("Workspace file path (e.g. vfx/vortex.png or /work/audio/swallow.wav).")] string path,
        [Description("When true (default), returns base64Content; when false, decodes and returns utf8Text.")] bool asBase64 = true,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<ArtCraftTools>(() => ReadWorkspaceCoreAsync(path, asBase64, cancellationToken));

    private async Task<CallToolResult> ListWorkspaceCoreAsync(string folder, CancellationToken cancellationToken)
    {
        var stamped = StampNonGuest(WorkspaceListName);
        var storage = await ResolveWorkspaceStorageAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
        var relativeFolder = NormalizeOptionalFolder(folder);
        var storedFolder = relativeFolder.Length == 0 ? "/work" : $"/work/{relativeFolder}";
        var target = await WalkAsync(storage, relativeFolder, cancellationToken).ConfigureAwait(false)
            ?? throw new DirectoryNotFoundException($"Workspace folder '{storedFolder}' was not found.");
        if (target.Kind != ItemKind.Folder)
        {
            throw new ArgumentException($"Workspace path '{storedFolder}' is a file, not a folder.", nameof(folder));
        }

        var children = await ListAllChildrenAsync(storage, target.Id, cancellationToken).ConfigureAwait(false);
        var entries = children.Select(item => BuildWorkspaceEntry(stamped.Brain, relativeFolder, item)).ToArray();
        var containerFolder = $"{MountRoot}/brains/{stamped.Brain.Value}/workspace" + (relativeFolder.Length == 0 ? string.Empty : $"/{relativeFolder}");
        return McpToolResults.Json(
            new ArtCraftWorkspaceListResult(stamped.Brain.Value, storedFolder, containerFolder, entries),
            KernelMcpJsonContext.Default.ArtCraftWorkspaceListResult);
    }

    private ArtCraftWorkspaceEntry BuildWorkspaceEntry(BrainId brainId, string relativeFolder, Item item)
    {
        var rel = relativeFolder.Length == 0 ? item.Name : $"{relativeFolder}/{item.Name}";
        var isFolder = item.Kind == ItemKind.Folder;
        var container = isFolder
            ? $"{MountRoot}/brains/{brainId.Value}/workspace/{rel}"
            : ArtCraftWorkspaceMount.ToContainerPath(brainId, rel, MountRoot);
        return new ArtCraftWorkspaceEntry(item.Name, isFolder ? "folder" : "file", $"/work/{rel}", container, item.Size, item.Modified);
    }

    private async Task<CallToolResult> WriteWorkspaceCoreAsync(
        string path, string? base64Content, string? utf8Text, string? studio, CancellationToken cancellationToken)
    {
        var stamped = StampNonGuest(WorkspaceWriteName);
        if ((base64Content is null) == (utf8Text is null))
        {
            throw new ArgumentException("Provide exactly one of base64Content or utf8Text.");
        }

        var bytes = base64Content is not null ? Convert.FromBase64String(base64Content) : Encoding.UTF8.GetBytes(utf8Text!);
        var relative = ArtCraftWorkspaceMount.NormalizeRelativePath(path);
        var storage = await ResolveWorkspaceStorageAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
        await WriteStreamedFileAsync(storage, relative, path, bytes, cancellationToken).ConfigureAwait(false);
        return McpToolResults.Json(
            BuildWriteResult(stamped.Brain, relative, bytes.LongLength, studio),
            KernelMcpJsonContext.Default.ArtCraftWorkspaceWriteResult);
    }

    private async Task WriteStreamedFileAsync(IStorage storage, string relative, string rawPath, byte[] bytes, CancellationToken ct)
    {
        var slash = relative.LastIndexOf('/');
        var (folderPath, fileName) = slash < 0 ? (string.Empty, relative) : (relative[..slash], relative[(slash + 1)..]);
        var parentFolder = await EnsureFolderAsync(storage, folderPath, ct).ConfigureAwait(false);
        if (await FindChildAsync(storage, parentFolder.Id, fileName, ct).ConfigureAwait(false) is { Kind: ItemKind.Folder })
        {
            throw new ArgumentException($"'{rawPath}' already exists as a folder.", nameof(rawPath));
        }

        var plan = WritePlan.WriteFile(parentFolder.Id, fileName, ReadOnlyMemory<byte>.Empty, ConflictPolicy.Overwrite) with { Inline = null };
        await using var writer = await storage.OpenWrite(plan, ct).ConfigureAwait(false);
        await writer.Content.WriteAsync(bytes, ct).ConfigureAwait(false);
        _ = await writer.Commit(ct).ConfigureAwait(false);
    }

    private ArtCraftWorkspaceWriteResult BuildWriteResult(BrainId brainId, string relative, long byteLength, string? studio)
    {
        var storedPath = ArtCraftWorkspaceMount.ToStoredPath(relative);
        var containerPath = ArtCraftWorkspaceMount.ToContainerPath(brainId, relative, MountRoot);
        var resolvedStudio = !string.IsNullOrWhiteSpace(studio) ? StudioId.Parse(studio).Value : ArtCraftCatalog.FindByExtension(relative)?.Id;
        if (!string.IsNullOrWhiteSpace(resolvedStudio) && !string.Equals(resolvedStudio, ArtCraftCatalog.HubId, StringComparison.OrdinalIgnoreCase))
        {
            notifier?.PublishDocumentUpdated(brainId.Value, resolvedStudio, storedPath);
        }

        var studioWebUrl = !string.IsNullOrWhiteSpace(resolvedStudio) ? $"/artcraft/{resolvedStudio}/?doc={Uri.EscapeDataString(storedPath)}" : null;
        return new ArtCraftWorkspaceWriteResult(storedPath, containerPath, byteLength, resolvedStudio, studioWebUrl);
    }

    private async Task<CallToolResult> ReadWorkspaceCoreAsync(string path, bool asBase64, CancellationToken cancellationToken)
    {
        var stamped = StampNonGuest(WorkspaceReadName);
        var relative = ArtCraftWorkspaceMount.NormalizeRelativePath(path);
        var storage = await ResolveWorkspaceStorageAsync(stamped.Brain, cancellationToken).ConfigureAwait(false);
        if (await WalkAsync(storage, relative, cancellationToken).ConfigureAwait(false) is not { Kind: ItemKind.File } item)
        {
            throw new FileNotFoundException($"Workspace file '/work/{relative}' was not found.");
        }

        var content = await storage.Read(item.Id, new ByteRange(0, MaxReadBytes + 1), cancellationToken).ConfigureAwait(false);
        var truncated = (item.Size is > MaxReadBytes) || content.Bytes.Length > MaxReadBytes;
        var bytes = content.Bytes.Length > MaxReadBytes ? content.Bytes.Slice(0, (int)MaxReadBytes).ToArray() : content.Bytes.ToArray();
        return McpToolResults.Json(
            new ArtCraftWorkspaceReadResult(
                ArtCraftWorkspaceMount.ToStoredPath(relative),
                ArtCraftWorkspaceMount.ToContainerPath(stamped.Brain, relative, MountRoot),
                bytes.LongLength, asBase64 ? Convert.ToBase64String(bytes) : null, asBase64 ? null : Encoding.UTF8.GetString(bytes), truncated),
            KernelMcpJsonContext.Default.ArtCraftWorkspaceReadResult);
    }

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

    private async Task<Item> EnsureFolderAsync(IStorage storage, string folderPath, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        var current = roots.Count > 0 ? roots[0] : throw new InvalidOperationException("Workspace storage has no root folder.");
        foreach (var segment in folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = await EnsureFolderSegmentAsync(storage, current, segment, ct).ConfigureAwait(false);
        }

        return current;
    }

    private async Task<Item> EnsureFolderSegmentAsync(IStorage storage, Item current, string segment, CancellationToken ct)
    {
        if (await FindChildAsync(storage, current.Id, segment, ct).ConfigureAwait(false) is { } existing)
        {
            return existing.Kind == ItemKind.Folder
                ? existing
                : throw new InvalidOperationException($"Workspace path segment '{segment}' is a file, not a folder.");
        }

        var opId = await storage.Write(WritePlan.CreateFolder(current.Id, segment, ConflictPolicy.Fail), ct).ConfigureAwait(false);
        if (operations is not null && (await OperationWait.For(operations, opId, ct).ConfigureAwait(false)).Result is OperationResult.Failed failed)
        {
            throw new InvalidOperationException($"Failed to create workspace folder '{segment}': {failed.Message}");
        }

        var created = await WaitForCreatedFolderAsync(storage, current.Id, segment, ct).ConfigureAwait(false);
        return created is { Kind: ItemKind.Folder }
            ? created
            : throw new InvalidOperationException($"Workspace folder '{segment}' did not appear after creation.");
    }

    private async Task<Item?> WaitForCreatedFolderAsync(IStorage storage, ItemId parentId, string segment, CancellationToken ct)
    {
        var created = await FindChildAsync(storage, parentId, segment, ct).ConfigureAwait(false);
        if (created is { Kind: ItemKind.Folder } || operations is not null)
        {
            return created;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25), _timeProvider);
        for (var attempt = 0; attempt < 5 && created is not { Kind: ItemKind.Folder } && await timer.WaitForNextTickAsync(ct).ConfigureAwait(false); attempt++)
        {
            created = await FindChildAsync(storage, parentId, segment, ct).ConfigureAwait(false);
        }

        return created;
    }
}
