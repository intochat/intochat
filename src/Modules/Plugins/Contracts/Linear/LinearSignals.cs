namespace IntoChat.OS.Modules.Linear.Signals;

// Action is create, update or remove (Linear's webhook actions; polling reports create or update). SubjectKey is
// "linear:{organization}:issue:{id}", the same across hops so a consumer dedupes on it with Version.
[DigitalBrain.Signal("linear.issue-changed")]
public sealed record LinearIssueChanged(
    string IssueId,
    string Identifier,
    string Action,
    string Version,
    string SubjectKey,
    string Title = "",
    string Url = "",
    string? State = null,
    string? Assignee = null,
    string? Team = null,
    string[]? Blocks = null,
    string[]? BlockedBy = null) : DigitalBrain.Signal;

// The comment text is untrusted workspace content and is not carried; Author is the commenter's display name.
[DigitalBrain.Signal("linear.comment-added")]
public sealed record LinearCommentAdded(
    string CommentId,
    string IssueId,
    string Identifier,
    string Author,
    string SubjectKey,
    string Url = "") : DigitalBrain.Signal;
