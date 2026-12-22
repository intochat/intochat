using IntoChat.OS.Neurons;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.ArtCraft;

[Neuron("artcraft.studio")]
internal sealed class ArtCraftStudioNeuron : Neuron, IArtCraftStudio
{
    private readonly IOptions<ArtCraftModuleOptions> _options;
    private readonly NativeFigCraftEngine _nativeFigCraft = new();
    private readonly NativeGridCraftEngine _nativeGridCraft = new();
    private readonly Backends.IStudio3dBackend[] _backends3d;
    private readonly Backends.IStudio3dDocumentSink? _documentSink;
    private readonly Backends.IProcess3dCommandRunner? _processRunner;

    [ActivatorUtilitiesConstructor]
    public ArtCraftStudioNeuron(
        IOptions<ArtCraftModuleOptions>? options = null,
        IEnumerable<Backends.IStudio3dBackend>? backends3d = null,
        Backends.IStudio3dDocumentSink? documentSink = null,
        Backends.IProcess3dCommandRunner? processRunner = null)
    {
        _options = options ?? global::Microsoft.Extensions.Options.Options.Create(new ArtCraftModuleOptions());
        _backends3d = backends3d?.ToArray() ?? [];
        _documentSink = documentSink;
        _processRunner = processRunner;
    }

    public Task<ArtCraftSession> Open(string app, CancellationToken ct = default)
        => ResolveBackend(StudioId.Parse(app)).OpenAsync(ct);

    public async Task<IReadOnlyList<ToolDescriptor>> ListTools(string app, string? filter = null, CancellationToken ct = default)
        => FilterTools(await ResolveBackend(StudioId.Parse(app)).ListToolsAsync(ct), filter);

    public Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var normalizedArgs = StudioJsonPayloads.NormalizeJsonObject(argsJson, nameof(argsJson));
        return ResolveBackend(StudioId.Parse(app)).RunToolAsync(toolName, normalizedArgs, ct);
    }

    public async Task<StudioEditResult> EditDocument(
        string app,
        string documentPath,
        string commandId,
        string paramsJson = "{}",
        string? outputPath = null,
        byte[]? inputBytes = null,
        CancellationToken ct = default)
    {
        _ = inputBytes;
        ArgumentException.ThrowIfNullOrWhiteSpace(documentPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);
        var normalizedParams = StudioJsonPayloads.NormalizeJsonObject(paramsJson, nameof(paramsJson));
        var request = new DocumentEditSpec(documentPath.Trim(), commandId.Trim(), normalizedParams, outputPath?.Trim());
        var result = await ResolveBackend(StudioId.Parse(app)).EditDocumentAsync(request, ct);
        if (!string.IsNullOrWhiteSpace(result.OutputDocument))
        {
            _documentSink?.OnDocumentExported(Id.Brain.Value, result.App, result.OutputDocument);
        }
        return result;
    }

    internal static string FormatPreviewDataUrl(ToolResult screenshotResult)
        => !screenshotResult.IsError
            && screenshotResult.Blobs is { Length: > 0 } blobs
            && !string.IsNullOrWhiteSpace(blobs[0].Data)
                ? $"data:{blobs[0].MediaType};base64,{blobs[0].Data}"
                : string.Empty;

    private IStudioBackend ResolveBackend(StudioId studio)
    {
        var (descriptor, mcpUrl, webPath) = _options.Value.For(studio);
        if (mcpUrl is not null)
        {
            return new McpStudioBackend(Id.Brain, Brain, studio, descriptor, mcpUrl, webPath, _options.Value.WorkspaceMountRoot);
        }
        if (string.Equals(studio.Value, "figcraft", StringComparison.OrdinalIgnoreCase))
        {
            return new NativeFigCraftBackend(Id.Brain, studio, descriptor, webPath, _options.Value.WorkspaceMountRoot, _nativeFigCraft);
        }
        if (string.Equals(studio.Value, "solidcraft", StringComparison.OrdinalIgnoreCase) && _backends3d.Length > 0)
        {
            var preferred3d = _backends3d.FirstOrDefault(static b => string.Equals(b.BackendId, Backends.ScultaMcp3dBackend.Id, StringComparison.OrdinalIgnoreCase))
                ?? _backends3d[0];
            return new Studio3dBackendAdapter(Id.Brain, webPath, _options.Value.WorkspaceMountRoot, preferred3d, _backends3d);
        }
        if (!string.IsNullOrWhiteSpace(descriptor.CliBinary)
            && NativeCliStudioBackend.TryResolveCliBinary(descriptor.CliBinary, out var cliPath))
        {
            return new NativeCliStudioBackend(Id.Brain, studio, descriptor, cliPath, webPath, _options.Value.WorkspaceMountRoot, _processRunner);
        }
        if (string.Equals(studio.Value, "gridcraft", StringComparison.OrdinalIgnoreCase))
        {
            return new NativeGridCraftBackend(Id.Brain, studio, descriptor, webPath, _options.Value.WorkspaceMountRoot, _nativeGridCraft);
        }
        throw new InvalidOperationException($"{descriptor.Title} has no MCP server in this deployment.");
    }

    private static IReadOnlyList<ToolDescriptor> FilterTools(IReadOnlyList<ToolDescriptor> tools, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) { return tools; }
        var term = filter.Trim();
        return
        [
            .. tools.Where(t =>
                t.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || t.Description.Contains(term, StringComparison.OrdinalIgnoreCase)),
        ];
    }
}
