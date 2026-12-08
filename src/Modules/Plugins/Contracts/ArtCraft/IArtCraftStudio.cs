using DigitalBrain.Contracts;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

// One per brain, keyed {brain}/artcraft. Open connects the brain to the app's MCP server (its tools then
// appear in search) and answers where the app's own page is served for the shell's browser.
[NeuronAlias("artcraft.studio"), DefaultNeuronType("artcraft.studio"), DefaultNeuronKey(StudioKey)]
public interface IArtCraftStudio
{
    // The studio neuron's key within a brain.
    const string StudioKey = "artcraft";

    [DigitalBrain.Contracts.CallTimeout(120000)] Task<ArtCraftSession> Open(string app, CancellationToken ct = default);

    [DigitalBrain.Contracts.CallTimeout(120000)] Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default);

    [DigitalBrain.Contracts.CallTimeout(120000)]
    Task<StudioEditResult> EditDocument(
        string app,
        string documentPath,
        string commandId,
        string paramsJson = "{}",
        string? outputPath = null,
        byte[]? inputBytes = null,
        CancellationToken ct = default);
}

// McpKey is the brain's IMcpServer for the app; WebUrl is null when the deployment serves no page for it.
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
