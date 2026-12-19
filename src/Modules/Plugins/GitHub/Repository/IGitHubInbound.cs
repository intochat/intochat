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

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<GitHubTwinResult> Query(GitHubTwinOp op, CancellationToken ct = default);

    Task<GitHubTwinResult> Mutate(GitHubTwinOp op, CancellationToken ct = default);
}

internal enum GitHubTwinOpKind
{
    GetDefaultBranch,
    ListOpenIssues,
    ListOpenPullRequests,
    GetIssue,
    GetPullRequest,
    GetPullRequestDiff,
    CreateIssue,
    CommentOnIssue,
    EditIssue,
    AddIssueLabels,
    RemoveIssueLabel,
    AssignIssue,
    SetIssueOpenState,
    CreatePullRequest,
    PushBranch,
    CommentOnPullRequest,
    ReplyToReviewComment,
    SubmitReview,
    MarkPullRequestReadyForReview,
    MergePullRequest,
    ClosePullRequest,
}

[GenerateSerializer, Alias("github.twin-op")]
internal sealed record GitHubTwinOp(
    [property: Id(0)] GitHubTwinOpKind Kind,
    [property: Id(1)] int Number = 0,
    [property: Id(2)] long CommentId = 0,
    [property: Id(3)] string? TextA = null,
    [property: Id(4)] string? TextB = null,
    [property: Id(5)] string? TextC = null,
    [property: Id(6)] bool Flag = false,
    [property: Id(7)] string[]? Items = null,
    [property: Id(8)] string[]? SecondaryItems = null,
    [property: Id(9)] GitHubPrState? PrState = null,
    [property: Id(10)] GitHubReviewVerdict Verdict = default,
    [property: Id(11)] GitHubInlineComment[]? InlineComments = null,
    [property: Id(12)] GitHubMergeMethod MergeMethod = default,
    [property: Id(13)] string? TextD = null);

[GenerateSerializer, Alias("github.twin-result")]
internal sealed record GitHubTwinResult(
    [property: Id(0)] string? Text = null,
    [property: Id(1)] string[]? Texts = null,
    [property: Id(2)] GitHubIssueSummary[]? IssueSummaries = null,
    [property: Id(3)] GitHubPrSummary[]? PrSummaries = null,
    [property: Id(4)] GitHubIssueState? Issue = null,
    [property: Id(5)] GitHubPrState? PullRequest = null,
    [property: Id(6)] GitHubComment? Comment = null,
    [property: Id(7)] GitHubReview? Review = null);

[GenerateSerializer, Alias("github.hook-delivery")]
internal sealed record GitHubHookDelivery(
    [property: Id(0)] string Hook,
    [property: Id(1)] string DeliveryId,
    [property: Id(2)] string Event,
    [property: Id(3)] byte[] Body,
    [property: Id(4)] string? Signature,
    [property: Id(5)] bool Forwarded);
