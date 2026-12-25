using IntoChat.Contracts;
using Orleans;

namespace IntoChat.Modules.Apps;

[NeuronAlias("vibe.studio"), DefaultNeuronType("vibe.studio"), DefaultNeuronKey("default")]
public interface IVibeAppStudio : IGrainWithStringKey
{
    Task<VibeComposeResult> ComposeAsync(VibeComposeRequest request, CancellationToken ct = default);

    Task<VibeActionResult> ActAsync(string appId, string action, string? payloadJson = null, CancellationToken ct = default);

    Task<VibePinnedApp> PinAsAppAsync(string appId, string? title = null, CancellationToken ct = default);

    Task<VibePinnedApp> ForkAppAsync(string sourceAppId, string prompt, string newAppId, CancellationToken ct = default);
}

[GenerateSerializer, Alias("vibe.compose-request")]
public sealed record VibeComposeRequest(
    [property: Id(0)] string AppId,
    [property: Id(1)] string Title,
    [property: Id(2)] string A2UiMarkup,
    [property: Id(3)] string[] WiredActions,
    [property: Id(4)] string[]? ConsentedPermissions = null);

[GenerateSerializer, Alias("vibe.compose-result")]
public sealed record VibeComposeResult(
    [property: Id(0)] string AppId,
    [property: Id(1)] bool Accepted,
    [property: Id(2)] long Generation,
    [property: Id(3)] string ViewAddress,
    [property: Id(4)] string[] Violations);

[GenerateSerializer, Alias("vibe.action-result")]
public sealed record VibeActionResult(
    [property: Id(0)] string AppId,
    [property: Id(1)] string Action,
    [property: Id(2)] bool Accepted,
    [property: Id(3)] long Generation,
    [property: Id(4)] string? Error = null);

[GenerateSerializer, Alias("vibe.pinned-app")]
public sealed record VibePinnedApp(
    [property: Id(0)] string AppId,
    [property: Id(1)] string Title,
    [property: Id(2)] string ViewAddress,
    [property: Id(3)] string A2UiMarkup,
    [property: Id(4)] string[] WiredActions,
    [property: Id(5)] DateTimeOffset PinnedAtUtc,
    [property: Id(6)] string? ForkedFromAppId = null,
    [property: Id(7)] string? ForkPrompt = null);
