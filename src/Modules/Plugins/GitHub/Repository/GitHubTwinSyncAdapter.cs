using DigitalBrain;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubTwinSyncAdapter
{
    public static (string Action, string? EventId, GitHubComment? Comment) ClassifyIssueWebhook(
        GitHubIssueState issue, RepositoryEvent trigger, string repositoryFact, long repositoryId, DateTimeOffset now)
    {
        if (trigger.Event == "issue_comment")
        {
            var commentId = trigger.CommentId ?? 0;
            var author = trigger.CommentAuthor ?? "commenter";
            var body = trigger.CommentBody ?? "";
            var url = !string.IsNullOrWhiteSpace(trigger.CommentUrl) ? trigger.CommentUrl! : $"{issue.Url}#issuecomment-{commentId}";
            var comment = commentId > 0
                ? new GitHubComment(commentId, author, body, GitHubIssueState.FenceUntrustedComment(repositoryFact, repositoryId, issue.Number, commentId, author, body), url, trigger.CommentCreatedAt ?? now)
                : null;
            var eventId = commentId > 0 ? GitHubTwinEvents.IssueCommented(commentId) : $"issue-comment:{issue.Number}:{trigger.BodyHash[..Math.Min(12, trigger.BodyHash.Length)]}";
            return ("commented", eventId, comment);
        }

        return trigger.Action switch
        {
            "opened" => ("opened", GitHubTwinEvents.IssueOpened(issue.Number), null),
            "reopened" => ("reopened", GitHubTwinEvents.IssueReopened(issue.Number), null),
            "edited" => ("edited", GitHubTwinEvents.IssueEdited(issue.Number, issue.Title, issue.Body), null),
            "labeled" => ("labeled", !string.IsNullOrWhiteSpace(trigger.Label)
                ? GitHubTwinEvents.IssueLabeled(issue.Number, trigger.Label!)
                : $"issue:{issue.Number}:labeled:{string.Join(',', issue.Labels.Order(StringComparer.OrdinalIgnoreCase))}", null),
            "closed" => ("closed", GitHubTwinEvents.IssueClosed(issue.Number), null),
            _ => (trigger.Action ?? "updated", null, null),
        };
    }

    public static Task SyncPullRequestTwinAsync(
        IBrain brain, string repositoryFact, long repositoryId, DateTimeOffset now,
        GitHubPrState pr, GitHubPrSummary? previous, RepositoryEvent? trigger, CancellationToken cancellationToken)
    {
        var sync = brain.Get<IGitHubPullRequestSync>(GitHubPullRequestKey.Of(repositoryFact, pr.Number));
        var actor = trigger?.Actor ?? trigger?.MergedBy ?? trigger?.CommentAuthor ?? pr.Author;

        if (trigger?.Number == pr.Number)
        {
            if (trigger.Event == "pull_request_review") { return SyncReviewAsync(sync, repositoryFact, repositoryId, now, pr, trigger, cancellationToken); }
            if (trigger.Event is GitHubWebhookHandler.PullRequestCommentEvent or "pull_request_review_comment") { return SyncCommentAsync(sync, repositoryFact, repositoryId, now, pr, trigger, cancellationToken); }
            if (trigger.Event == "pull_request") { return SyncPrLifecycleAsync(sync, pr, trigger, actor, cancellationToken); }
        }

        return SyncCatchupPrAsync(sync, pr, previous, trigger, actor, cancellationToken);
    }

    private static Task SyncReviewAsync(
        IGitHubPullRequestSync sync, string repoFact, long repoId, DateTimeOffset now, GitHubPrState pr, RepositoryEvent trigger, CancellationToken ct)
    {
        var reviewId = trigger.ReviewId ?? 0;
        var reviewer = trigger.CommentAuthor ?? "reviewer";
        var body = trigger.ReviewBody ?? "";
        var review = reviewId > 0
            ? new GitHubReview(reviewId, reviewer, GitHubRepositorySource.ParseReviewVerdict(trigger.ReviewState), body,
                GitHubPrState.FenceUntrustedReview(repoFact, repoId, pr.Number, reviewId, reviewer, body),
                trigger.ReviewCommitSha ?? pr.HeadSha, trigger.ReviewSubmittedAt ?? now, trigger.ReviewUrl ?? "")
            : null;
        var eventId = reviewId > 0 ? GitHubTwinEvents.PrReviewed(reviewId) : $"pr-review:{pr.Number}:{trigger.BodyHash[..Math.Min(12, trigger.BodyHash.Length)]}";
        return sync.ApplyInbound(pr, eventId, "reviewed", reviewer, review, null, null, ct);
    }

    private static Task SyncCommentAsync(
        IGitHubPullRequestSync sync, string repoFact, long repoId, DateTimeOffset now, GitHubPrState pr, RepositoryEvent trigger, CancellationToken ct)
    {
        var commentId = trigger.CommentId ?? 0;
        var author = trigger.CommentAuthor ?? "commenter";
        var body = trigger.CommentBody ?? "";
        var comment = commentId > 0
            ? new GitHubComment(commentId, author, body, GitHubIssueState.FenceUntrustedComment(repoFact, repoId, pr.Number, commentId, author, body),
                trigger.CommentUrl ?? "", trigger.CommentCreatedAt ?? now, trigger.CommentPath, trigger.CommentLine)
            : null;
        var eventId = commentId > 0 ? GitHubTwinEvents.PrCommented(commentId) : $"pr-comment:{pr.Number}:{trigger.BodyHash[..Math.Min(12, trigger.BodyHash.Length)]}";
        return sync.ApplyInbound(pr, eventId, "commented", author, null, comment, null, ct);
    }

    private static Task SyncPrLifecycleAsync(IGitHubPullRequestSync sync, GitHubPrState pr, RepositoryEvent trigger, string actor, CancellationToken ct)
    {
        var (kind, eventId) = trigger.Action switch
        {
            "opened" => ("opened", GitHubTwinEvents.PrOpened(pr.Number)),
            "reopened" => ("reopened", GitHubTwinEvents.PrReopened(pr.Number)),
            "synchronize" => ("synchronized", GitHubTwinEvents.PrSynchronized(pr.Number, pr.HeadSha)),
            "closed" when trigger.Merged || pr.Merged => ("merged", GitHubTwinEvents.PrMerged(pr.Number)),
            "closed" => ("closed", GitHubTwinEvents.PrClosed(pr.Number)),
            "ready_for_review" => ("ready_for_review", GitHubTwinEvents.PrReady(pr.Number, pr.HeadSha)),
            _ => (trigger.Action ?? "updated", $"pr:{pr.Number}:{trigger.Action}:{pr.Revision}"),
        };
        return sync.ApplyInbound(pr, eventId, kind, actor, null, null, trigger.RequestedReviewer, ct);
    }

    private static Task SyncCatchupPrAsync(
        IGitHubPullRequestSync sync, GitHubPrState pr, GitHubPrSummary? previous, RepositoryEvent? trigger, string actor, CancellationToken ct)
    {
        if (previous is null) { return sync.ApplyInbound(pr, GitHubTwinEvents.PrOpened(pr.Number), "opened", actor, null, null, null, ct); }
        if (!string.Equals(previous.HeadSha, pr.HeadSha, StringComparison.Ordinal)) { return sync.ApplyInbound(pr, GitHubTwinEvents.PrSynchronized(pr.Number, pr.HeadSha), "synchronized", actor, null, null, null, ct); }
        if (previous.IsDraft && !pr.IsDraft) { return sync.ApplyInbound(pr, GitHubTwinEvents.PrReady(pr.Number, pr.HeadSha), "ready_for_review", actor, null, null, null, ct); }
        if (!string.Equals(previous.CiStatus, pr.CiStatus, StringComparison.Ordinal) || trigger?.Event is "check_run" or "check_suite" or "status" or "workflow_run")
        {
            return sync.ApplyInbound(pr, GitHubTwinEvents.PrChecksChanged(pr.Number, pr.CiRevision), "checks_changed", actor, null, null, null, ct);
        }

        return sync.ApplyInbound(pr, null, "updated", actor, null, null, null, ct);
    }
}
