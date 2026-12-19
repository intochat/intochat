using DigitalBrain;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

internal readonly record struct DocumentEditSpec(string DocumentPath, string CommandId, string ParamsJson, string? OutputPath);

internal interface IStudioBackend
{
    Task<ArtCraftSession> OpenAsync(CancellationToken ct);
    Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct);
    Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct);
    Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct);
}

internal sealed class Studio3dBackendAdapter(
    BrainId brainId,
    string webPath,
    string workspaceMountRoot,
    Backends.IStudio3dBackend primary,
    Backends.IStudio3dBackend[] allBackends) : IStudioBackend
{
    public Task<ArtCraftSession> OpenAsync(CancellationToken ct)
        => primary.OpenSessionAsync(brainId, webPath, ct);

    public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
    {
        var merged = new List<ToolDescriptor>();
        foreach (var backend in allBackends) { merged.AddRange(await backend.ListToolsAsync(ct)); }
        return merged;
    }

    public Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
    {
        var target = toolName.StartsWith("blender_", StringComparison.OrdinalIgnoreCase)
            ? (allBackends.FirstOrDefault(static b => string.Equals(b.BackendId, Backends.BlenderCompartmentBackend.Id, StringComparison.OrdinalIgnoreCase)) ?? primary)
            : primary;
        return target.RunToolAsync(brainId, workspaceMountRoot, toolName, argsJson, ct);
    }

    public Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
    {
        var useBlender = edit.DocumentPath.EndsWith(".blend", StringComparison.OrdinalIgnoreCase)
            || edit.CommandId.StartsWith("blender.", StringComparison.OrdinalIgnoreCase);
        var target = useBlender
            ? (allBackends.FirstOrDefault(static b => string.Equals(b.BackendId, Backends.BlenderCompartmentBackend.Id, StringComparison.OrdinalIgnoreCase)) ?? primary)
            : primary;
        return target.EditAndExportGlbAsync(brainId, workspaceMountRoot, edit.DocumentPath, edit.CommandId, edit.ParamsJson, edit.OutputPath, ct);
    }
}

internal sealed class NativeFigCraftBackend(
    BrainId brainId,
    StudioId studio,
    ArtCraftAppDescriptor descriptor,
    string webPath,
    string workspaceMountRoot,
    NativeFigCraftEngine engine) : IStudioBackend
{
    public Task<ArtCraftSession> OpenAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new ArtCraftSession(studio.Value, descriptor.Title, $"{brainId.Value}/{NativeFigCraftEngine.NativeMcpKeySuffix}", webPath));
    }

    public Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(NativeFigCraftEngine.BuiltInTools);
    }

    public Task<ToolResult> RunToolAsync(string toolName, string argsJson, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(engine.ExecuteTool(brainId, workspaceMountRoot, toolName, argsJson));
    }

    public Task<StudioEditResult> EditDocumentAsync(DocumentEditSpec edit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var resolvedOutput = ResolveOutputPath(edit.DocumentPath, edit.OutputPath, descriptor.OutputFormat);
        var runPayload = StudioJsonPayloads.BuildNativeCommand(edit.CommandId, edit.DocumentPath, resolvedOutput, edit.ParamsJson);
        var runResult = engine.ExecuteTool(brainId, workspaceMountRoot, "run_command", runPayload);
        if (runResult.IsError)
        {
            throw new InvalidOperationException($"{descriptor.Title} command '{edit.CommandId}' failed: {runResult.Text}");
        }
        var shotResult = engine.ExecuteTool(brainId, workspaceMountRoot, "screenshot", StudioJsonPayloads.BuildPath(resolvedOutput));
        return Task.FromResult(new StudioEditResult(studio.Value, edit.CommandId, edit.DocumentPath, resolvedOutput, ArtCraftStudioNeuron.FormatPreviewDataUrl(shotResult)));
    }

    private static string ResolveOutputPath(string documentPath, string? outputPath, string defaultFormat)
    {
        if (!string.IsNullOrWhiteSpace(outputPath)) { return outputPath; }
        var stem = Path.GetFileNameWithoutExtension(documentPath);
        var isLocalHostPath = Path.IsPathRooted(documentPath)
            && !documentPath.Replace('\\', '/').StartsWith("/work", StringComparison.OrdinalIgnoreCase);
        return isLocalHostPath
            ? Path.Combine(Path.GetDirectoryName(documentPath)!, $"{stem}.edited.{defaultFormat}")
            : $"/work/{stem}.edited.{defaultFormat}";
    }
}
