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
    [Id(12)] public LinearIssueSnapshot[] Issues { get; set; } = [];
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
    // The sealed OAuth grant of a disconnected workspace that Linear has not confirmed revoked yet (kept apart from Secrets, which
    // a disconnect clears), and how often revoking it failed. Cleared once Linear takes the revocation.
    [Id(22)] public DigitalBrain.Capabilities.Secrets.SealedSecret? RevokeAccess { get; set; }
    [Id(23)] public DigitalBrain.Capabilities.Secrets.SealedSecret? RevokeRefresh { get; set; }
    [Id(24)] public int RevokeAttempts { get; set; }
}
