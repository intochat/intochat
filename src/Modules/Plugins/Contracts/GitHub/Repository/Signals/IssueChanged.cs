namespace IntoChat.OS.Modules.Microsoft.GitHub.Signals;

// Action is the GitHub action (opened, edited, labeled, assigned, closed, reopened, created for a comment). Assignee is set
// for assigned; CommentAuthor for a comment.
[DigitalBrain.Signal("github.issue-changed")]
public sealed record IssueChanged(
    int Number,
    string Action,
    string Version,
    string SubjectKey,
    string Title = "",
    string Url = "",
    string? Assignee = null,
    string? CommentAuthor = null,
    string Repository = "") : DigitalBrain.Signal;

// A reply draft (PreviewIssueComment) is stored and waits for a person to post or dismiss it. It is not an IssueChanged, so a
// triage unit that drafts on IssueChanged never wakes itself.
[DigitalBrain.Signal("github.issue-reply-drafted")]
public sealed record IssueReplyDrafted(
    int Number,
    string PreviewId,
    string SubjectKey,
    string Repository = "",
    string Title = "",
    string Url = "") : DigitalBrain.Signal;
