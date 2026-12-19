using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed class GitHubRepositorySource : IGitHubRepositorySource
{
    public const string HttpClientName = "IntoChat.OS.GitHub.Api";
    internal const int EvidenceBudgetBytes = 131072;

    private readonly GitHubHttpClient _http;
    private readonly GitHubIssuesClient _issues;
    private readonly GitHubPullRequestsClient _pulls;
    private readonly GitHubPullRequestMutationsClient _pullMutations;

    public GitHubRepositorySource(
        GitHubInstallationTokens tokens,
        IEgress egress,
        TimeProvider? time = null,
        ILogger<GitHubRepositorySource>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(egress);
        _http = new GitHubHttpClient(tokens, egress, time ?? TimeProvider.System, (ILogger?)logger ?? NullLogger<GitHubRepositorySource>.Instance);
        _issues = new GitHubIssuesClient(_http);
        _pulls = new GitHubPullRequestsClient(_http, new GitHubChecksClient(_http));
        _pullMutations = new GitHubPullRequestMutationsClient(_http, _issues, _pulls);
    }

    public async Task<string> GetDefaultBranchAsync(GitHubRepository repository, CancellationToken cancellationToken)
    {
        var response = await _http.GetAsync<GitHubRepoMetaWire>(repository, repository.RepositoryPath, cancellationToken).ConfigureAwait(false);
        return response.Body.DefaultBranch is { Length: > 0 } branch ? branch : "main";
    }

    public Task<GitHubIssueState> GetIssueAsync(GitHubRepository repository, int number, CancellationToken cancellationToken)
        => _issues.GetIssueAsync(repository, number, cancellationToken);

    public Task<GitHubIssueSummary[]> ListOpenIssuesAsync(GitHubRepository repository, string? label, string? assignee, CancellationToken cancellationToken)
        => _issues.ListOpenIssuesAsync(repository, label, assignee, cancellationToken);

    public Task<GitHubIssueState> CreateIssueAsync(GitHubRepository repository, string title, string body, string[]? labels, string[]? assignees, CancellationToken cancellationToken)
        => _issues.CreateIssueAsync(repository, title, body, labels, assignees, cancellationToken);

    public Task<GitHubComment> CommentOnIssueAsync(GitHubRepository repository, int issueNumber, string body, CancellationToken cancellationToken)
        => _issues.CommentOnIssueAsync(repository, issueNumber, body, cancellationToken);

    public Task<GitHubIssueState> EditIssueAsync(GitHubRepository repository, int issueNumber, string? title, string? body, CancellationToken cancellationToken)
        => _issues.EditIssueAsync(repository, issueNumber, title, body, cancellationToken);

    public Task<string[]> AddIssueLabelsAsync(GitHubRepository repository, int issueNumber, string[] labels, CancellationToken cancellationToken)
        => _issues.AddIssueLabelsAsync(repository, issueNumber, labels, cancellationToken);

    public Task<string[]> RemoveIssueLabelAsync(GitHubRepository repository, int issueNumber, string label, CancellationToken cancellationToken)
        => _issues.RemoveIssueLabelAsync(repository, issueNumber, label, cancellationToken);

    public Task<string[]> AssignIssueAsync(GitHubRepository repository, int issueNumber, string[] logins, CancellationToken cancellationToken)
        => _issues.AssignIssueAsync(repository, issueNumber, logins, cancellationToken);

    public Task<GitHubIssueState> SetIssueOpenStateAsync(GitHubRepository repository, int issueNumber, bool open, CancellationToken cancellationToken)
        => _issues.SetIssueOpenStateAsync(repository, issueNumber, open, cancellationToken);

    public Task<GitHubPrState> GetPullRequestAsync(GitHubRepository repository, int number, CancellationToken cancellationToken)
        => _pulls.GetPullRequestAsync(repository, number, cancellationToken);

    public Task<GitHubPrSummary[]> ListOpenPullRequestsAsync(GitHubRepository repository, string? baseBranch, CancellationToken cancellationToken)
        => _pulls.ListOpenPullRequestsAsync(repository, baseBranch, cancellationToken);

    public Task<string> GetPullRequestDiffAsync(GitHubRepository repository, GitHubPrState state, CancellationToken cancellationToken)
        => _pulls.GetPullRequestDiffAsync(repository, state, cancellationToken);

    public Task PushBranchAsync(GitHubRepository repository, string branch, string expectedCommitSha, CancellationToken cancellationToken)
        => _pullMutations.PushBranchAsync(repository, branch, expectedCommitSha, cancellationToken);

    public Task<GitHubPrState> CreatePullRequestAsync(GitHubRepository repository, string title, string head, string baseBranch, string body, bool draft, CancellationToken cancellationToken)
        => _pullMutations.CreatePullRequestAsync(repository, title, head, baseBranch, body, draft, cancellationToken);

    public Task<GitHubComment> CommentOnPullRequestAsync(GitHubRepository repository, int prNumber, string body, CancellationToken cancellationToken)
        => _pullMutations.CommentOnPullRequestAsync(repository, prNumber, body, cancellationToken);

    public Task<GitHubComment> ReplyToReviewCommentAsync(GitHubRepository repository, int prNumber, long commentId, string body, CancellationToken cancellationToken)
        => _pullMutations.ReplyToReviewCommentAsync(repository, prNumber, commentId, body, cancellationToken);

    public Task<GitHubReview> SubmitReviewAsync(GitHubRepository repository, int prNumber, string headSha, GitHubReviewVerdict verdict, string body, GitHubInlineComment[]? comments, CancellationToken cancellationToken)
        => _pullMutations.SubmitReviewAsync(repository, prNumber, headSha, verdict, body, comments, cancellationToken);

    public Task MarkPullRequestReadyForReviewAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken)
        => _pullMutations.MarkPullRequestReadyForReviewAsync(repository, prNumber, cancellationToken);

    public Task<string> MergePullRequestAsync(GitHubRepository repository, int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken cancellationToken)
        => _pullMutations.MergePullRequestAsync(repository, prNumber, method, expectedHeadSha, cancellationToken);

    public Task ClosePullRequestAsync(GitHubRepository repository, int prNumber, CancellationToken cancellationToken)
        => _pullMutations.ClosePullRequestAsync(repository, prNumber, cancellationToken);

    internal static GitHubReviewVerdict ParseReviewVerdict(string? state) => GitHubPullRequestMutationsClient.ParseReviewVerdict(state);
    internal static bool IsSha(string value) => GitHubHttpClient.IsSha(value);
    internal static string Hash(string text) => GitHubHttpClient.Hash(text);
}
