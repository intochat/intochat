using IntoChat.Contracts;
using IntoChat.Neurons;
using IntoChat.Sdk.Storage;
using Orleans.Concurrency;

namespace ArtCraft.Software.Suite.Contracts;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IWebViewBridge : INeuron
{
    const string TypeName = "ui.webview-bridge";
    const string DefaultKey = "default";

    [ReadOnly]
    Task<bool> HasActiveSessionAsync(string studioId, CancellationToken ct = default);

    Task OpenStudioWindowAsync(string appTarget, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")]
    Task<bool> WaitForReadyAsync(string studioId, TimeSpan timeout, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")]
    Task<string> InvokeDomToolAsync(string studioId, string tool, string paramsJson, TimeSpan timeout, CancellationToken ct = default);

    [Orleans.ResponseTimeout("00:02:00")]
    Task<StudioSaveResult> SaveActiveDocumentAsync(string studioId, string? saveAsPath, TimeSpan timeout, CancellationToken ct = default);

    Task NotifyDocumentUpdatedAsync(string studioId, StorageRef documentRef, CancellationToken ct = default);
}
