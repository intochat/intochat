using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Kernel.Mcp.Tools;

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
