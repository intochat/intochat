using IntoChat.OS.Host.Webhooks;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

// One delivery to a connection's hook. Signed carries the signature header for the connection's own secret; Forwarded means
// the hooks route already verified IntoChat Cloud's service assertion for this brain and spent it.
[GenerateSerializer, Alias("github.hook-delivery")]
internal sealed record GitHubHookDelivery(
    [property: Id(0)] string Hook,
    [property: Id(1)] string DeliveryId,
    [property: Id(2)] string Event,
    [property: Id(3)] byte[] Body,
    [property: Id(4)] string? Signature,
    [property: Id(5)] bool Forwarded);

// Reached only by the GitHub module acting as itself: the hooks route, the App webhook and the hooks refresher. The connection
// neuron's grain type is its connector id, so the default grain type is "github".
[DigitalBrain.Contracts.NeuronAlias("github.inbound"), DigitalBrain.Contracts.DefaultNeuronType("github")]
internal interface IGitHubInbound
{
    // The coordinates of a connected repository, or null when it is not connected.
    [DigitalBrain.Contracts.ReadOnlyCall] Task<GitHubRepository?> Coordinates();

    // A delivery to this connection's hook: checked against its own sealed secret (or already verified as forwarded),
    // deduped by delivery id and applied.
    Task<WebhookOutcome> AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken = default);

    // A registered App's delivery, routed by installation and repository after the App's secret proved it.
    Task<bool> AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken = default);

    // Registers the hook under the current public URL (again when force is set or the URL changed), then catches up once.
    Task RefreshHook(bool force);

    // Binds connection/mcp/github to this connection's token, when it is connected with a user token or a PAT (another GitHub
    // connection was disconnected); true when it bound.
    Task<bool> RebindMcp();

    Task Revoke(string reason);
}
