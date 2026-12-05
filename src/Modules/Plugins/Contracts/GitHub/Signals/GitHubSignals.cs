namespace IntoChat.OS.Modules.Microsoft.GitHub.Signals;

[DigitalBrain.Signal("github.issue.opened")]
public sealed record GitHubIssueOpened(
    string Repository,
    int Number,
    string Title,
    string Url,
    string Author = "",
    string[]? Labels = null,
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.issue.edited")]
public sealed record GitHubIssueEdited(
    string Repository,
    int Number,
    string Title,
    string Url,
    string Actor = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.issue.commented")]
public sealed record GitHubIssueCommented(
    string Repository,
    int Number,
    long CommentId,
    string CommentUrl,
    string Author = "",
    string Title = "",
    string Url = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.issue.labeled")]
public sealed record GitHubIssueLabeled(
    string Repository,
    int Number,
    string[] Labels,
    string Actor = "",
    string Title = "",
    string Url = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.issue.closed")]
public sealed record GitHubIssueClosed(
    string Repository,
    int Number,
    string Title = "",
    string Url = "",
    string Actor = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.opened")]
public sealed record GitHubPrOpened(
    string Repository,
    int Number,
    string Title,
    string Url,
    string HeadSha,
    string BaseBranch = "main",
    string Author = "",
    bool IsDraft = false,
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.synchronized")]
public sealed record GitHubPrSynchronized(
    string Repository,
    int Number,
    string HeadSha,
    string Title = "",
    string Url = "",
    bool IsDraft = false,
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.reviewed")]
public sealed record GitHubPrReviewed(
    string Repository,
    int Number,
    long ReviewId,
    GitHubReviewVerdict Verdict,
    string Reviewer = "",
    string HeadSha = "",
    string Title = "",
    string Url = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.checks-changed")]
public sealed record GitHubPrChecksChanged(
    string Repository,
    int Number,
    string HeadSha,
    string? CiStatus,
    string Title = "",
    string Url = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.merged")]
public sealed record GitHubPrMerged(
    string Repository,
    int Number,
    string MergeSha,
    string HeadSha = "",
    string MergedBy = "",
    string Title = "",
    string Url = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.ready-for-review")]
public sealed record GitHubPrReadyForReview(
    string Repository,
    int Number,
    string HeadSha,
    string Title = "",
    string Url = "",
    string Actor = "",
    string? EventId = null) : DigitalBrain.Signal;

[DigitalBrain.Signal("github.pr.closed")]
public sealed record GitHubPrClosed(
    string Repository,
    int Number,
    string Title = "",
    string Url = "",
    string Actor = "",
    string? EventId = null) : DigitalBrain.Signal;
