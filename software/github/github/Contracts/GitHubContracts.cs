using Orleans.Concurrency;

namespace GitHub.Software.GitHub.Contracts;

public sealed class GitHubOptions
{
    public string ApiBaseUrl { get; set; } = "https://api.github.com/";
}

[GenerateSerializer, Immutable, Alias("github.pr.summary")]
public sealed record GitHubPrSummary(
    [property: Id(0)] int Number,
    [property: Id(1)] string Title,
    [property: Id(2)] string Author,
    [property: Id(3)] string HeadSha);

[GenerateSerializer, Immutable, Alias("github.issue.summary")]
public sealed record GitHubIssueSummary(
    [property: Id(0)] int Number,
    [property: Id(1)] string Title,
    [property: Id(2)] string State);

[Signal("github.pr.opened")]
[GenerateSerializer, Immutable, Alias("github.signal.pr-opened")]
public sealed record GitHubPrOpened(
    [property: Id(0)] string Repo,
    [property: Id(1)] int Number,
    [property: Id(2)] string Title,
    [property: Id(3)] string Author,
    [property: Id(4)] string HeadSha) : Signal;

[Signal("github.pr.reviewed")]
[GenerateSerializer, Immutable, Alias("github.signal.pr-reviewed")]
public sealed record GitHubPrReviewed(
    [property: Id(0)] string Repo,
    [property: Id(1)] int Number,
    [property: Id(2)] string Verdict,
    [property: Id(3)] string Body) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IGitHubRepo : INeuron
{
    const string TypeName = "github.repo";

    Task<int> SyncAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<int[]> KnownPullRequestsAsync(CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IGitHubPullRequest : INeuron
{
    const string TypeName = "github.pr";

    Task SubmitReviewAsync(string verdict, string body, CancellationToken ct = default);

    [ReadOnly]
    Task<string?> LastVerdictAsync(CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IGitHubIssue : INeuron
{
    const string TypeName = "github.issue";

    Task<GitHubIssueSummary> PostCommentAsync(string body, CancellationToken ct = default);
}
