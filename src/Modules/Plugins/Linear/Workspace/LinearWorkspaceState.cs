using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Secrets;

namespace IntoChat.OS.Modules.Linear;

[GenerateSerializer, Alias("linear.workspace-state")]
internal sealed record LinearWorkspaceState : ConnectionState
{
    [Id(8)] public string OrganizationId { get; set; } = "";
    [Id(9)] public string OrganizationName { get; set; } = "";
    [Id(10)] public string UrlKey { get; set; } = "";
    [Id(11)] public string ViewerName { get; set; } = "";
    [Id(13)] public string[] ProcessedDeliveries { get; set; } = [];
    [Id(14)] public DateTimeOffset? IssuesSyncedAt { get; set; }
    [Id(15)] public DateTimeOffset? CommentsSyncedAt { get; set; }
    [Id(16)] public DateTimeOffset? LastWebhookAt { get; set; }
    [Id(17)] public string? HookId { get; set; }
    [Id(18)] public string? PendingSignInState { get; set; }
    [Id(19)] public string? WebhookId { get; set; }
    [Id(20)] public string? HookUrl { get; set; }
    [Id(21)] public DateTimeOffset? PendingSignInExpiresAt { get; set; }
    [Id(22)] public PendingRevoke[] PendingRevokes { get; set; } = [];
    [Id(23)] public bool BrokeredGrant { get; set; }
    [Id(24)] public LinearIssueRef[] KnownIssues { get; set; } = [];
}

[GenerateSerializer, Alias("linear.issue-ref")]
internal sealed record LinearIssueRef(
    [property: Id(0)] string Id,
    [property: Id(1)] string Identifier,
    [property: Id(2)] string TeamKey,
    [property: Id(3)] string? Project,
    [property: Id(4)] DateTimeOffset UpdatedAt);

[GenerateSerializer, Alias("linear.connection-view")]
internal sealed record LinearConnectionView(
    [property: Id(0)] string ConnectionId,
    [property: Id(1)] bool Connected,
    [property: Id(2)] string? OrganizationId,
    [property: Id(3)] string? Organization,
    [property: Id(4)] string? UrlKey,
    [property: Id(5)] string? Viewer,
    [property: Id(6)] int KnownIssueCount,
    [property: Id(7)] DateTimeOffset? LastSyncedAt,
    [property: Id(8)] DateTimeOffset? LastWebhookAt,
    [property: Id(9)] bool RevokePending = false,
    [property: Id(10)] string[]? RevokeByHand = null,
    [property: Id(11)] string[]? TeamKeys = null);

[GenerateSerializer, Alias("linear.pending-revoke")]
internal sealed record PendingRevoke(
    [property: Id(0)] SealedSecret Access,
    [property: Id(1)] SealedSecret? Refresh,
    [property: Id(2)] bool Brokered,
    [property: Id(3)] int Attempts,
    [property: Id(4)] DateTimeOffset Since,
    [property: Id(5)] bool Stopped = false,
    [property: Id(6)] bool NoClient = false,
    [property: Id(7)] string Workspace = "");
