namespace IntoChat.OS.Modules.Tools;

public sealed record ToolDescriptor(
    string Name,
    string Title,
    string Description,
    string InputSchema,
    bool ReadOnly);

public sealed record ToolSet(
    string Title,
    ToolDescriptor[] Tools);

public sealed record ToolResult(
    bool IsError,
    string Text,
    ToolBlob[] Blobs);

public sealed record ToolBlob(
    string MediaType,
    string Data,
    string? Uri = null);
