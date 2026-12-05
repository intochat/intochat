using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[DigitalBrain.Contracts.NeuronAlias("github.inbound"), DigitalBrain.Contracts.DefaultNeuronType("github")]
internal interface IGitHubInbound
{
    [DigitalBrain.Contracts.ReadOnlyCall] Task<GitHubRepository?> Coordinates();

    Task<WebhookOutcome> AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken = default);

    Task<bool> AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken = default);

    Task RefreshHook(bool force);

    Task<bool> RebindMcp();

    Task Revoke(string reason);

    // Authenticated twin operations executed inside the connection neuron's zero-token credential scope.
    Task<string> ExecuteGetDefaultBranch(CancellationToken ct = default);
    Task<GitHubIssueSummary[]> ExecuteListOpenIssues(string? label, string? assignee, CancellationToken ct = default);
    Task<GitHubPrSummary[]> ExecuteListOpenPullRequests(string? baseBranch, CancellationToken ct = default);
    Task<GitHubIssueState> ExecuteGetIssue(int number, CancellationToken ct = default);
    Task<GitHubIssueState> ExecuteCreateIssue(string title, string body, string[]? labels, string[]? assignees, CancellationToken ct = default);
    Task<GitHubComment> ExecuteCommentOnIssue(int issueNumber, string body, CancellationToken ct = default);
    Task<GitHubIssueState> ExecuteEditIssue(int issueNumber, string? title, string? body, CancellationToken ct = default);
    Task<string[]> ExecuteAddIssueLabels(int issueNumber, string[] labels, CancellationToken ct = default);
    Task<string[]> ExecuteRemoveIssueLabel(int issueNumber, string label, CancellationToken ct = default);
    Task<string[]> ExecuteAssignIssue(int issueNumber, string[] logins, CancellationToken ct = default);
    Task<GitHubIssueState> ExecuteSetIssueOpenState(int issueNumber, bool open, CancellationToken ct = default);
    Task<GitHubPrState> ExecuteGetPullRequest(int number, CancellationToken ct = default);
    Task<GitHubPrState> ExecuteCreatePullRequest(string title, string head, string baseBranch, string body, bool draft, CancellationToken ct = default);
    Task ExecutePushBranch(string branch, string expectedCommitSha, CancellationToken ct = default);
    Task<string> ExecuteGetPullRequestDiff(GitHubPrState state, CancellationToken ct = default);
    Task<GitHubComment> ExecuteCommentOnPullRequest(int prNumber, string body, CancellationToken ct = default);
    Task<GitHubComment> ExecuteReplyToReviewComment(int prNumber, long commentId, string body, CancellationToken ct = default);
    Task<GitHubReview> ExecuteSubmitReview(int prNumber, string headSha, GitHubReviewVerdict verdict, string body, GitHubInlineComment[]? comments, CancellationToken ct = default);
    Task ExecuteMarkPullRequestReadyForReview(int prNumber, CancellationToken ct = default);
    Task<string> ExecuteMergePullRequest(int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken ct = default);
    Task ExecuteClosePullRequest(int prNumber, CancellationToken ct = default);
}

[GenerateSerializer, Alias("github.hook-delivery")]
internal sealed record GitHubHookDelivery(
    [property: Id(0)] string Hook,
    [property: Id(1)] string DeliveryId,
    [property: Id(2)] string Event,
    [property: Id(3)] byte[] Body,
    [property: Id(4)] string? Signature,
    [property: Id(5)] bool Forwarded);
