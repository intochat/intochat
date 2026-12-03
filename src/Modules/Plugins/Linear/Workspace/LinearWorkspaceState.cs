using DigitalBrain.Capabilities.Connections;

namespace IntoChat.OS.Modules.Linear;

// Ids start at 8, after the connection base's own fields.
[GenerateSerializer, Alias("linear.workspace-state")]
internal sealed record LinearWorkspaceState : ConnectionState
{
    [Id(8)] public string OrganizationId { get; set; } = "";
    [Id(9)] public string OrganizationName { get; set; } = "";
    [Id(10)] public string UrlKey { get; set; } = "";
    [Id(11)] public string ViewerName { get; set; } = "";
    // Field 12 previously held the capped 256-issue array; left unused for binary compatibility.
    [Id(13)] public string[] ProcessedDeliveries { get; set; } = [];
    [Id(14)] public DateTimeOffset? IssuesSyncedAt { get; set; }
    [Id(15)] public DateTimeOffset? CommentsSyncedAt { get; set; }
    [Id(16)] public DateTimeOffset? LastWebhookAt { get; set; }
    // The opaque id of this connection's hook, POST /hooks/linear/{HookId}; its secret is sealed in Secrets["hook"].
    [Id(17)] public string? HookId { get; set; }
    // A cloud-brokered sign-in this connection started; its PKCE verifier is sealed in Secrets["oauth-verifier"].
    [Id(18)] public string? PendingSignInState { get; set; }
    // Linear's id of the organization webhook this connection created.
    [Id(19)] public string? WebhookId { get; set; }
    // The hook URL last registered; a different public URL registers again.
    [Id(20)] public string? HookUrl { get; set; }
    // When the pending sign-in lapses; the connection stops asking the cloud after it.
    [Id(21)] public DateTimeOffset? PendingSignInExpiresAt { get; set; }
    // Every sealed OAuth grant of an earlier connection of this workspace that Linear has not confirmed revoked yet, kept apart from
    // Secrets (which a disconnect clears). One is removed only once Linear takes its revocation; a later disconnect adds, never
    // replaces.
    [Id(22)] public PendingRevoke[] PendingRevokes { get; set; } = [];
    // Whether the current grant came through IntoChat Cloud's broker, whose client secret only the cloud holds.
    [Id(23)] public bool BrokeredGrant { get; set; }
    // Lightweight routing index from Linear issue UUID to aggregate twin keys (Identifier, Team, Project).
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
    [property: Id(0)] DigitalBrain.Capabilities.Secrets.SealedSecret Access,
    [property: Id(1)] DigitalBrain.Capabilities.Secrets.SealedSecret? Refresh,
    [property: Id(2)] bool Brokered,
    [property: Id(3)] int Attempts,
    [property: Id(4)] DateTimeOffset Since,
    // The cloud answered not_grant_owner: it will never revoke this grant, so it is no longer tried and the person revokes it in Linear.
    [property: Id(5)] bool Stopped = false,
    // The last try found no client id to revoke with; it is still tried, and the person is told how to revoke it in Linear meanwhile.
    [property: Id(6)] bool NoClient = false,
    // The workspace's name when it was disconnected, for the notice.
    [property: Id(7)] string Workspace = "");
