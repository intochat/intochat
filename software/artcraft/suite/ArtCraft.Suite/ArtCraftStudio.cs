using System.Globalization;
using System.Text.Json;
using Orleans;
using Orleans.Runtime;

namespace ArtCraft.Suite;

[GrainType(IArtCraftStudio.TypeName)]
public sealed class ArtCraftStudio(
    ISoftwareMcpToolProvider? mcpTools = null,
    IStudioWindowBridge? windowBridge = null,
    ArtCraftHeadlessWorkspaceEngine? headlessEngine = null,
    TimeProvider? clock = null) : Grain, IArtCraftStudio
{
    private static readonly TimeSpan DefaultRpcTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AutoWakeTimeout = TimeSpan.FromSeconds(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ArtCraftHeadlessWorkspaceEngine _headless = headlessEngine ?? new ArtCraftHeadlessWorkspaceEngine(clock: clock ?? TimeProvider.System);

    public async Task<StudioSessionInfo> OpenDocumentAsync(string studioId, string workspacePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspacePath);

        var descriptor = ArtCraftCatalog.Get(studioId);
        var normalized = ArtCraftWorkspaceMount.NormalizeRelativePath(workspacePath);
        var brainId = ResolveBrainId();

        var appTarget = $"artcraft:{descriptor.Id}?doc={Uri.EscapeDataString(normalized)}";
        if (windowBridge is not null)
        {
            await windowBridge.OpenWindowAsync(brainId, appTarget, ct);
        }

        var studioUrl = $"{descriptor.StaticWebPath}?doc={Uri.EscapeDataString(normalized)}";
        return new StudioSessionInfo(descriptor.Id, normalized, studioUrl, _clock.GetUtcNow());
    }

    public async Task<string> InvokeStudioToolAsync(string studioId, string tool, string paramsJson = "{}", CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);

        var descriptor = ArtCraftCatalog.Get(studioId);
        var brainId = ResolveBrainId();

        if (windowBridge is not null && windowBridge.HasActiveSession(brainId, descriptor.Id))
        {
            return await windowBridge.InvokeAsync(brainId, descriptor.Id, tool, paramsJson, DefaultRpcTimeout, ct);
        }

        if (await TryInvokeMcpAsync(descriptor, tool, paramsJson, ct) is { } mcpContent)
        {
            return mcpContent;
        }

        if (await TryAutoWakeAndInvokeAsync(brainId, descriptor, tool, paramsJson, ct) is { } wokeContent)
        {
            return wokeContent;
        }

        var executed = await _headless.ExecuteToolAsync(brainId, descriptor.Id, tool, paramsJson, ct);
        windowBridge?.PublishDocumentUpdated(brainId, descriptor.Id, executed.WorkspacePath);
        return JsonSerializer.Serialize(executed, ArtCraftStudioJsonContext.Default.ArtCraftToolExecutionResult);
    }

    public Task<string> ReadStudioStateJsonAsync(string studioId, string? workspacePath = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        var descriptor = ArtCraftCatalog.Get(studioId);
        return _headless.ReadStateJsonAsync(ResolveBrainId(), descriptor.Id, workspacePath, ct);
    }

    public Task NotifyDocumentChangedAsync(string studioId, string workspacePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studioId);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspacePath);

        var descriptor = ArtCraftCatalog.Get(studioId);
        var normalized = ArtCraftWorkspaceMount.NormalizeRelativePath(workspacePath);
        windowBridge?.PublishDocumentUpdated(ResolveBrainId(), descriptor.Id, normalized);
        return Task.CompletedTask;
    }

    private async Task<string?> TryInvokeMcpAsync(ArtCraftAppDescriptor descriptor, string tool, string paramsJson, CancellationToken ct)
    {
        if (mcpTools is null)
        {
            return null;
        }

        try
        {
            var result = await mcpTools.InvokeToolAsync(new SoftwareId("artcraft", descriptor.Id), tool, paramsJson, ct: ct);
            return result.Succeeded
                ? (string.IsNullOrWhiteSpace(result.Content) ? "{}" : result.Content)
                : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<string?> TryAutoWakeAndInvokeAsync(
        string brainId,
        ArtCraftAppDescriptor descriptor,
        string tool,
        string paramsJson,
        CancellationToken ct)
    {
        if (windowBridge is null)
        {
            return null;
        }

        await windowBridge.OpenWindowAsync(brainId, $"artcraft:{descriptor.Id}", ct);
        var ready = await windowBridge.WaitForBridgeReadyAsync(brainId, descriptor.Id, AutoWakeTimeout, ct);
        return ready
            ? await windowBridge.InvokeAsync(brainId, descriptor.Id, tool, paramsJson, DefaultRpcTimeout, ct)
            : null;
    }

    private string ResolveBrainId()
    {
        if (GrainContext is null)
        {
            return "owner";
        }

        var rawKey = this.GetPrimaryKeyString();
        if (NeuronId.TryParse(rawKey, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed.Brain.Value;
        }

        var colon = rawKey.IndexOf(':');
        return colon > 0 ? rawKey[..colon] : "owner";
    }
}
