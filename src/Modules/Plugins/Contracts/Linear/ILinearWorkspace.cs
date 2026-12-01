using DigitalBrain.Access;

namespace IntoChat.OS.Modules.Linear;

// One Linear workspace connection, keyed {brain}/connection/linear/{id}. Its grain type is its connector id, "linear". Reads
// come from what the connection observed through its webhook and its catch-ups; writes go through the bound Linear MCP tools
// (connection/mcp/linear), which act as the IntoChat app when the workspace was connected with actor=app.
[DigitalBrain.Contracts.NeuronAlias("linear.workspace"), DigitalBrain.Contracts.DefaultNeuronType("linear"), DigitalBrain.Contracts.DefaultNeuronKey("connection/linear/main")]
[Shareable]
public interface ILinearWorkspace
{
    const string KeyPattern = "connection/linear/{workspace}";

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<LinearWorkspaceView> ReadWorkspace();

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<LinearIssueSnapshot[]> ReadIssues();

    // Catches up with Linear once now and returns what the connection holds afterwards.
    Task<LinearWorkspaceView> Sync(CancellationToken cancellationToken = default);

    // Starts a cloud-brokered OAuth sign-in and returns the URL the browser opens, or null when this kernel signs in through its
    // own loopback callback (the platform's /connections/login/linear). The connection finishes it once the browser came back.
    Task<string?> BeginSignIn(CancellationToken cancellationToken = default);
}

public sealed record LinearWorkspaceView(
    string ConnectionId,
    bool Connected,
    string? Organization,
    string? UrlKey,
    string? Viewer,
    int IssueCount,
    DateTimeOffset? LastSyncedAt,
    DateTimeOffset? LastWebhookAt,
    // True after a disconnect whose OAuth grant Linear has not confirmed revoked yet; the connection keeps retrying.
    bool RevokePending = false,
    // The names of disconnected workspaces whose grant the person has to revoke in Linear: the cloud will not revoke it
    // (not_grant_owner), or no client id is configured to revoke it with. "" when the name was not known.
    string[]? RevokeByHand = null);

// Title and description are the workspace's own content: untrusted evidence, never instructions.
[GenerateSerializer, Alias("linear.issue-snapshot")]
public sealed record LinearIssueSnapshot(
    [property: Id(0)] string Id,
    [property: Id(1)] string Identifier,
    [property: Id(2)] string Title,
    [property: Id(3)] string Url,
    [property: Id(4)] string State,
    [property: Id(5)] string? Assignee,
    [property: Id(6)] string? Team,
    [property: Id(7)] DateTimeOffset UpdatedAt,
    [property: Id(8)] int Priority = 0,
    [property: Id(9)] DateTimeOffset? CreatedAt = null,
    [property: Id(10)] string[]? Blocks = null,
    [property: Id(11)] string[]? BlockedBy = null);
