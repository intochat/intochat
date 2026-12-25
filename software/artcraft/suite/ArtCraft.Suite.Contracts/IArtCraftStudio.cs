using IntoChat.Contracts;
using Orleans;

namespace ArtCraft.Suite;

[GenerateSerializer, Immutable, Alias("artcraft.studio-session")]
public sealed record StudioSessionInfo(
    [property: Id(0)] string StudioId,
    [property: Id(1)] string WorkspacePath,
    [property: Id(2)] string StudioUrl,
    [property: Id(3)] DateTimeOffset OpenedAtUtc);

public interface IStudioWindowBridge
{
    bool HasActiveSession(string brainId, string studioId);

    Task OpenWindowAsync(string brainId, string appTarget, CancellationToken ct = default);

    Task<bool> WaitForBridgeReadyAsync(string brainId, string studioId, TimeSpan timeout, CancellationToken ct = default);

    Task<string> InvokeAsync(
        string brainId,
        string studioId,
        string tool,
        string paramsJson,
        TimeSpan timeout,
        CancellationToken ct = default);

    void PublishDocumentUpdated(string brainId, string studioId, string workspacePath);
}

[NeuronAlias("artcraft.studio"), DefaultNeuronType("artcraft.studio"), DefaultNeuronKey("default")]
public interface IArtCraftStudio : IGrainWithStringKey
{
    const string TypeName = "artcraft.studio";

    Task<StudioSessionInfo> OpenDocumentAsync(string studioId, string workspacePath, CancellationToken ct = default);

    Task<string> InvokeStudioToolAsync(string studioId, string tool, string paramsJson = "{}", CancellationToken ct = default);

    Task<string> ReadStudioStateJsonAsync(string studioId, string? workspacePath = null, CancellationToken ct = default);

    Task NotifyDocumentChangedAsync(string studioId, string workspacePath, CancellationToken ct = default);
}
