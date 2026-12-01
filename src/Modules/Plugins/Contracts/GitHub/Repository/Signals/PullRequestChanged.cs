namespace IntoChat.OS.Modules.Microsoft.GitHub.Signals;

// New kinds are appended so stored and wired values keep their numbers.
public enum PullRequestKind
{
    Opened,
    Updated,
    ReadyForReview,
    ChecksChanged,
    Closed,
    // A review was submitted or dismissed; ReviewState names it (approved, changes_requested, commented, dismissed).
    Reviewed,
    // Someone commented on the PR conversation or on its diff; CommentAuthor names them.
    Commented,
    // A reviewer (a login or a team slug) was asked to review; RequestedReviewer names them.
    ReviewRequested,
}

// CiStatus is success, failure or pending once the PR's checks are known. CommentBody is never set: comment text is untrusted
// repository content and is read through the repository, fenced, when a reader needs it.
[DigitalBrain.Signal("github.pull-request-changed")]
public sealed record PullRequestChanged(
    int Number,
    string Version,
    string SubjectKey,
    string? CiStatus = null,
    string? CommentAuthor = null,
    string? CommentBody = null,
    PullRequestKind Kind = PullRequestKind.Updated,
    string HeadSha = "",
    string Author = "",
    bool IsDraft = false,
    string Title = "",
    string Url = "",
    string? ReviewState = null,
    string? RequestedReviewer = null,
    string Repository = "") : DigitalBrain.Signal;
