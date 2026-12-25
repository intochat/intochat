using System.Globalization;
using Orleans;
using Orleans.Runtime;

namespace ArtCraft.Suite;

[GrainType(IArtCraftStudio.TypeName)]
public sealed class ArtCraftStudio(
    ISoftwareMcpToolProvider? mcpTools = null,
    IStudioWindowBridge? windowBridge = null,
    TimeProvider? clock = null) : Grain, IArtCraftStudio
{
    private static readonly TimeSpan DefaultRpcTimeout = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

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

        if (mcpTools is null)
        {
            throw new InvalidOperationException($"Neither an active WebView bridge nor ISoftwareMcpToolProvider is available for '{descriptor.Id}'.");
        }

        var result = await mcpTools.InvokeToolAsync(
            new SoftwareId("artcraft", descriptor.Id),
            tool,
            paramsJson,
            ct: ct);

        return result.Succeeded
            ? (string.IsNullOrWhiteSpace(result.Content) ? "{}" : result.Content)
            : throw new InvalidOperationException(result.Error ?? $"MCP tool '{tool}' failed on '{descriptor.Id}'.");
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
