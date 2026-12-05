using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

/// <summary>1:1 DDD aggregate twin for a connected GitHub repository, keyed by <c>{owner}/{repo}</c>.</summary>
[NeuronAlias("github.repo"), DefaultNeuronType("github.repo")]
[Shareable]
public interface IGitHubRepo
{
    const string KeyPattern = "{owner}/{repo}";

    [ReadOnlyCall]
    Task<GitHubRepoState> State(CancellationToken ct = default);

    [ReadOnlyCall]
    Task<GitHubIssueSummary[]> OpenIssues(string? label = null, string? assignee = null, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<GitHubPrSummary[]> OpenPullRequests(string? baseBranch = null, CancellationToken ct = default);

    Task<GitHubIssueSummary> CreateIssue(string title, string body = "", string[]? labels = null, string[]? assignees = null, CancellationToken ct = default);

    Task<GitHubPrSummary> CreatePullRequest(string title, string head, string baseBranch = "main", string body = "", bool draft = false, CancellationToken ct = default);

    Task PushBranch(string branch, string expectedCommitSha, CancellationToken ct = default);
}

/// <summary>Internal module-only synchronization face for <see cref="IGitHubRepo"/>.</summary>
[DigitalBrain.Access.Internal, DefaultNeuronType("github.repo")]
public interface IGitHubRepoSync
{
    [OneWayCall]
    Task SyncMetadata(GitHubRepoState metadata, CancellationToken ct = default);

    [OneWayCall]
    Task UpsertIssueSummary(GitHubIssueSummary summary, CancellationToken ct = default);

    [OneWayCall]
    Task UpsertPrSummary(GitHubPrSummary summary, CancellationToken ct = default);

    Task ReconcileSummaries(GitHubIssueSummary[] issues, GitHubPrSummary[] pullRequests, DateTimeOffset? lastWebhookAt, CancellationToken ct = default);
}

[GenerateSerializer, Alias("github.repo-state")]
public sealed record GitHubRepoState
{
    [Id(0)] public long RepositoryId { get; init; }
    [Id(1)] public string Owner { get; init; } = "";
    [Id(2)] public string Name { get; init; } = "";
    [Id(3)] public string DefaultBranch { get; init; } = "main";
    [Id(4)] public bool Connected { get; init; }
    [Id(5)] public string ConnectionKey { get; init; } = "";
    [Id(6)] public GitHubIssueSummary[] OpenIssues { get; init; } = [];
    [Id(7)] public GitHubPrSummary[] OpenPullRequests { get; init; } = [];
    [Id(8)] public DateTimeOffset? LastSyncedAt { get; init; }
    [Id(9)] public DateTimeOffset? LastWebhookAt { get; init; }
    [Id(10)] public string[] SeenEventIds { get; init; } = [];
}

[GenerateSerializer, Alias("github.issue-summary")]
public sealed record GitHubIssueSummary(
    [property: Id(0)] int Number,
    [property: Id(1)] string Title,
    [property: Id(2)] string Url,
    [property: Id(3)] bool IsOpen,
    [property: Id(4)] string Author,
    [property: Id(5)] string[] Labels,
    [property: Id(6)] string[] Assignees,
    [property: Id(7)] int CommentCount,
    [property: Id(8)] DateTimeOffset CreatedAt,
    [property: Id(9)] DateTimeOffset? UpdatedAt = null,
    [property: Id(10)] string Repository = "");

[GenerateSerializer, Alias("github.pr-summary")]
public sealed record GitHubPrSummary(
    [property: Id(0)] int Number,
    [property: Id(1)] string Title,
    [property: Id(2)] string Url,
    [property: Id(3)] bool IsOpen,
    [property: Id(4)] bool IsDraft,
    [property: Id(5)] string Author,
    [property: Id(6)] string HeadBranch,
    [property: Id(7)] string BaseBranch,
    [property: Id(8)] string HeadSha,
    [property: Id(9)] string BaseSha,
    [property: Id(10)] string? MergeSha,
    [property: Id(11)] string? CiStatus,
    [property: Id(12)] DateTimeOffset CreatedAt,
    [property: Id(13)] DateTimeOffset? UpdatedAt = null,
    [property: Id(14)] string Repository = "");
