using IntoChat.Contracts;
using IntoChat.Modules.Tools;

namespace IntoChat.Modules.ArtCraft;

[NeuronAlias("artcraft.studio"), DefaultNeuronType("artcraft.studio"), DefaultNeuronKey(StudioKey)]
public interface IArtCraftStudio
{
    const string StudioKey = "artcraft";

    [Orleans.ResponseTimeout("00:02:00")] Task<ArtCraftSession> Open(string app, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")] Task<IReadOnlyList<ToolDescriptor>> ListTools(string app, string? filter = null, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")] Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")]
    Task<StudioEditResult> EditDocument(
        string app,
        string documentPath,
        string commandId,
        string paramsJson = "{}",
        string? outputPath = null,
        byte[]? inputBytes = null,
        CancellationToken ct = default);
}

[GenerateSerializer, Alias("artcraft.session")]
public sealed record ArtCraftSession(
    [property: Id(0)] string App,
    [property: Id(1)] string Title,
    [property: Id(2)] string McpKey,
    [property: Id(3)] string? WebUrl);

[GenerateSerializer, Alias("artcraft.edit-result")]
public sealed record StudioEditResult(
    [property: Id(0)] string App,
    [property: Id(1)] string CommandId,
    [property: Id(2)] string InputDocument,
    [property: Id(3)] string OutputDocument,
    [property: Id(4)] string PreviewDataUrl);
