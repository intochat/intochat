using ArtCraft.Suite;
using IntoChat.Modules.Microsoft.Playwright;
using IntoChat.UI.Protocol.Workspace;
using Orleans;

namespace IntoChat.Modules.Apps;

internal sealed class ArtCraftStudioWindowBridge(
    IGrainFactory? grainFactory = null,
    TimeProvider? clock = null) : IStudioWindowBridge
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public bool HasActiveSession(string brainId, string studioId)
        => StudioLoopbackWebViewRpc.HasActiveSession(brainId, studioId);

    public async Task OpenWindowAsync(string brainId, string appTarget, CancellationToken ct = default)
    {
        if (grainFactory is null)
        {
            return;
        }

        var workspace = grainFactory.GetGrain<IWorkspace>(IWorkspace.Key(brainId));
        _ = await workspace.OpenWindow(appTarget).ConfigureAwait(false);
    }

    public Task<bool> WaitForBridgeReadyAsync(string brainId, string studioId, TimeSpan timeout, CancellationToken ct = default)
        => ArtCraftWebEndpoints.WaitForStudioBridgeReadyAsync(brainId, studioId, timeout, _clock, ct);

    public Task<string> InvokeAsync(
        string brainId,
        string studioId,
        string tool,
        string paramsJson,
        TimeSpan timeout,
        CancellationToken ct = default)
        => StudioLoopbackWebViewRpc.InvokeAsync(brainId, studioId, tool, target: null, paramsJson, timeout, _clock, ct);

    public void PublishDocumentUpdated(string brainId, string studioId, string workspacePath)
        => ArtCraftWebEndpoints.PublishStudioDocumentUpdated(brainId, studioId, workspacePath);
}
