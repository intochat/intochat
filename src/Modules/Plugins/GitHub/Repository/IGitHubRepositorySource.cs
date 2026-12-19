namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal interface IGitHubRepositorySource
{
    Task<string> GetDefaultBranchAsync(GitHubRepository repository, CancellationToken cancellationToken)
        => Task.FromResult("main");

    Task<GitHubIssueState> GetIssueAsync(GitHubRepository repository, int number, CancellationToken cancellationToken);

    Task<GitHubIssueSummary[]> ListOpenIssuesAsync(GitHubRepository repository, string? label, string? assignee, CancellationToken cancellationToken);

    Task<GitHubIssueState> CreateIssueAsync(GitHubRepository repository, string title, string body, string[]? labels, string[]? assignees, CancellationToken cancellationToken);

    Task<GitHubComment> CommentOnIssueAsync(GitHubRepository repository, int issueNumber, string body, CancellationToken cancellationToken);

    Task<GitHubIssueState> EditIssueAsync(GitHubRepository repository, int issueNumber, string? title, string? body, CancellationToken cancellationToken);

    Task<string[]> AddIssueLabelsAsync(GitHubRepository repository, int issueNumber, string[] labels, CancellationToken cancellationToken);

    Task<string[]> RemoveIssueLabelAsync(GitHubRepository repository, int issueNumber, string label, CancellationToken cancellationToken);

    Task<string[]> AssignIssueAsync(GitHubRepository repository, int issueNumber, string[] logins, CancellationToken cancellationToken);

    Task<GitHubIssueState> SetIssueOpenStateAsync(GitHubRepository repository, int issueNumber, bool open, CancellationToken cancellationToken);

    Task<GitHubPrState> GetPullRequestAsync(GitHubRepository repository, int number, CancellationToken cancellationToken);

    Task<GitHubPrSummary[]> ListOpenPullRequestsAsync(GitHubRepository repository, string? baseBranch, CancellationToken cancellationToken);

    Task<string> GetPullRequestDiffAsync(GitHubRepository repository, GitHubPrState state, CancellationToken cancellationToken);

    Task PushBranchAsync(GitHubRepository repository, string branch, string expectedCommitSha, CancellationToken cancellationToken);

    Task<GitHubPrState> CreatePullRequestAsync(GitHubRepository repository, string title, string head, string baseBranch, string body, bool draft, CancellationToken cancellationToken);

    Task<GitHubComment> CommentOnPullRequestAsync(GitHubRepository repository, int prNumber, string body, CancellationToken cancellationToken);

    Task<GitHubComment> ReplyToReviewCommentAsync(GitHubRepository repository, int prNumber, long commentId, string body, CancellationToken cancellationToken);

    Task<GitHubReview> SubmitReviewAsync(GitHubRepository repository, int prNumber, string headSha, GitHubReviewVerdict verdict, string body, GitHubInlineComment[]? comments, CancellationToken cancellationToken);

    Task MarkPullRequestReadyForReviewAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken);

    Task<string> MergePullRequestAsync(GitHubRepository repository, int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken cancellationToken);

    Task ClosePullRequestAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken);
}
