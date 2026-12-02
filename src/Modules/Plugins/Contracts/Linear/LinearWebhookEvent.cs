namespace IntoChat.OS.Modules.Linear;

// One verified Linear webhook delivery as the ingress hands it to a workspace connection: the routing organization, the
// delivery id (Linear-Delivery), the payload's type and action, and the fields a signal carries. Titles and bodies are untrusted
// workspace content.
public sealed record LinearWebhookEvent(
    string Delivery,
    string Type,
    string Action,
    string OrganizationId,
    string? IssueId = null,
    string? Identifier = null,
    string? Title = null,
    string? Url = null,
    string? State = null,
    string? Assignee = null,
    string? Team = null,
    string? CommentId = null,
    string? CommentAuthor = null,
    DateTimeOffset? UpdatedAt = null,
    int Priority = 0,
    string[]? Blocks = null,
    string[]? BlockedBy = null,
    string? Description = null,
    string? Project = null,
    string? Milestone = null,
    string[]? Labels = null,
    string? CommentBody = null,
    DateTimeOffset? CreatedAt = null);
