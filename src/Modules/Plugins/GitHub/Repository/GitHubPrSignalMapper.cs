using DigitalBrain;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubPrSignalMapper
{
    public static Signal? Build(
        GitHubPrState state,
        string eventKind,
        string actor,
        string eventId,
        GitHubReview? review = null,
        GitHubComment? comment = null,
        string? targetSha = null) => eventKind switch
        {
            "opened" or "reopened" => new GitHubPrOpened(state.Repository, state.Number, state.Title, state.Url, state.HeadSha, state.BaseBranch, state.Author, state.IsDraft, eventId),
            "synchronized" => new GitHubPrSynchronized(state.Repository, state.Number, state.HeadSha, state.Title, state.Url, state.IsDraft, eventId),
            "reviewed" when review is not null => new GitHubPrReviewed(state.Repository, state.Number, review.Id, review.Verdict, review.Author, review.HeadSha, state.Title, state.Url, eventId),
            "checks_changed" => new GitHubPrChecksChanged(state.Repository, state.Number, state.HeadSha, state.CiStatus, state.Title, state.Url, eventId),
            "commented" when comment is not null => new GitHubIssueCommented(state.Repository, state.Number, comment.Id, comment.Url, comment.Author, state.Title, state.Url, eventId),
            "merged" => new GitHubPrMerged(state.Repository, state.Number, state.MergeSha ?? state.HeadSha, targetSha ?? state.HeadSha, actor, state.Title, state.Url, eventId),
            "ready_for_review" => new GitHubPrReadyForReview(state.Repository, state.Number, state.HeadSha, state.Title, state.Url, actor, eventId),
            "closed" => new GitHubPrClosed(state.Repository, state.Number, state.Title, state.Url, actor, eventId),
            _ => null,
        };
}
