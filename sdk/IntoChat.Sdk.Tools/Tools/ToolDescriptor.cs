namespace IntoChat.Modules.Tools;

[GenerateSerializer]
public sealed record ToolDescriptor(
    [property: Id(0)] string Name,
    [property: Id(1)] string Title,
    [property: Id(2)] string Description,
    [property: Id(3)] string InputSchema,
    [property: Id(4)] bool ReadOnly);

[GenerateSerializer]
public sealed record ToolSet(
    [property: Id(0)] string Title,
    [property: Id(1)] ToolDescriptor[] Tools);

[GenerateSerializer]
public sealed record ToolResult(
    [property: Id(0)] bool IsError,
    [property: Id(1)] string Text,
    [property: Id(2)] ToolBlob[] Blobs);

[GenerateSerializer]
public sealed record ToolBlob(
    [property: Id(0)] string MediaType,
    [property: Id(1)] string Data,
    [property: Id(2)] string? Uri = null);
