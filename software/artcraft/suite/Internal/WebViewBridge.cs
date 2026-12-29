using ArtCraft.Software.Suite.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Signals;
using Orleans.Concurrency;
using Orleans.Placement;

namespace ArtCraft.Software.Suite.Internal;

[GrainType(IWebViewBridge.TypeName), Reentrant, PreferLocalPlacement]
internal sealed class WebViewBridge(
    StudioBridgeHub hub,
    IGrainSignalSink? signalSink = null) : Neuron, IWebViewBridge
{
    public Task<bool> HasActiveSessionAsync(string studioId, CancellationToken ct = default)
        => Task.FromResult(hub.HasActiveSession(Id.Brain, studioId));

    public async Task OpenStudioWindowAsync(string appTarget, CancellationToken ct = default)
    {
        if (signalSink is null || string.IsNullOrWhiteSpace(appTarget))
        {
            return;
        }

        var trimmed = appTarget.Trim();
        string studioId = trimmed;
        string? docPath = null;
        var sep = trimmed.IndexOf("?doc=", StringComparison.OrdinalIgnoreCase);
        if (sep > 0)
        {
            studioId = trimmed[..sep].Trim();
            docPath = Uri.UnescapeDataString(trimmed[(sep + 5)..]);
        }

        var signal = new WindowOpenRequested(studioId, docPath, PopOut: true);
        await signalSink.PublishAsync(Id, signal, ephemeral: true, ct);
        await signalSink.PublishAsync(new NeuronId(Id.Brain, IArtCraftStudio.TypeName, studioId), signal, ephemeral: true, ct);
    }

    public Task<bool> WaitForReadyAsync(string studioId, TimeSpan timeout, CancellationToken ct = default)
        => hub.WaitForReadyAsync(Id.Brain, studioId, timeout, ct);

    public Task<string> InvokeDomToolAsync(string studioId, string tool, string paramsJson, TimeSpan timeout, CancellationToken ct = default)
        => hub.InvokeRequestAsync(Id.Brain, studioId, tool, paramsJson, timeout, ct);

    public Task<StudioSaveResult> SaveActiveDocumentAsync(string studioId, string? saveAsPath, TimeSpan timeout, CancellationToken ct = default)
        => hub.SaveActiveDocumentAsync(Id.Brain, studioId, saveAsPath, timeout, ct);

    public Task NotifyDocumentUpdatedAsync(string studioId, StorageRef documentRef, CancellationToken ct = default)
    {
        var raw = documentRef.Uri.Value ?? string.Empty;
        const string prefix = "storage://local/";
        var path = raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? raw[prefix.Length..] : raw;
        return hub.NotifyReloadAsync(Id.Brain, studioId, path, ct);
    }
}
