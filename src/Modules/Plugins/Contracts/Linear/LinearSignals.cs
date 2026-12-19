namespace IntoChat.OS.Modules.Linear.Signals;

[DigitalBrain.Signal("linear.issue.created")]
public sealed record LinearIssueCreated(
    string IssueId,
    string Identifier,
    string Title,
    string Url = "",
    string Status = "Todo",
    int Priority = 0,
    string? Assignee = null,
    string? Team = null,
    string? Project = null,
    string? Milestone = null,
    string[]? Labels = null,
    string[]? Blocks = null,
    string[]? BlockedBy = null,
    string SubjectKey = "",
    string Version = "") : DigitalBrain.Signal;

[DigitalBrain.Signal("linear.issue.transitioned")]
public sealed record LinearIssueTransitioned(
    string IssueId,
    string Identifier,
    string FromStatus,
    string ToStatus,
    string Title = "",
    string Url = "",
    string? Assignee = null,
    string? Team = null,
    string? Project = null,
    string? Milestone = null,
    string SubjectKey = "",
    string Version = "") : DigitalBrain.Signal;

[DigitalBrain.Signal("linear.issue.updated")]
public sealed record LinearIssueUpdated(
    string IssueId,
    string Identifier,
    string Title = "",
    string Url = "",
    string? Status = null,
    int Priority = 0,
    string? Assignee = null,
    string? Team = null,
    string? Project = null,
    string? Milestone = null,
    string[]? Labels = null,
    string[]? Blocks = null,
    string[]? BlockedBy = null,
    bool Removed = false,
    string SubjectKey = "",
    string Version = "") : DigitalBrain.Signal;

[DigitalBrain.Signal("linear.comment.added")]
public sealed record LinearCommentAdded(
    string CommentId,
    string IssueId,
    string Identifier,
    string Author,
    string SubjectKey,
    string Url = "") : DigitalBrain.Signal;
