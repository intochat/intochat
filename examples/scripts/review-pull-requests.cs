#:project ../../sdk/IntoChat.Client/IntoChat.Client.csproj
#:project ../../sdk/IntoChat.Sdk.AI/IntoChat.Sdk.AI.csproj
#:property PublishAot=false
using DigitalBrain;
using IntoChat.Client;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.AI.Agents;

// When a pull request opens, gets a new push, or becomes ready for review, an agent reviews its diff and posts once per head commit.
var repositoryFilter = Environment.GetEnvironmentVariable("REVIEW_REPOSITORY") ?? "";              // "" = every approved repository
var model = Environment.GetEnvironmentVariable("REVIEW_MODEL") ?? "deepseek/deepseek-v4.1-flash";  // "" = the brain's default
using var brain = new Brain("pr-review");

await foreach (var e in brain.On<GitHubPrOpened, GitHubPrSynchronized, GitHubPrReadyForReview>())
{
    var (repository, number, headSha, isDraft) = e.Signal switch
    {
        GitHubPrOpened opened => (opened.Repository, opened.Number, opened.HeadSha, opened.IsDraft),
        GitHubPrSynchronized sync => (sync.Repository, sync.Number, sync.HeadSha, sync.IsDraft),
        GitHubPrReadyForReview ready => (ready.Repository, ready.Number, ready.HeadSha, false),
        _ => default,
    };
    if (string.IsNullOrEmpty(repository) || isDraft) { continue; }
    if (repositoryFilter.Length > 0 && !string.Equals(repository, repositoryFilter, StringComparison.OrdinalIgnoreCase)) { continue; }

    var pr = brain.Get<IGitHubPullRequest>($"{repository}#{number}");
    var current = await pr.State();
    if (!current.IsOpen || current.IsDraft || current.HeadSha != headSha) { continue; }          // closed, draft, or a newer push will come

    var mark = $"<!-- intochat review {current.HeadSha} -->";                                    // one review per head commit
    if (current.Reviews.Any(review => review.Body.Contains(mark, StringComparison.Ordinal))) { continue; }   // posted before a crash

    var diff = await pr.Diff();
    var review = await brain.Get<IAgentAsk>($"review-{current.RepositoryId}-{number}-{current.HeadSha}")   // same head, same answer
        .Ask("You review pull requests. List concrete problems in the diff, most important first. Be brief.", $"#{number} {current.Title}\n\n{diff}", model);
    await pr.SubmitReview(GitHubReviewVerdict.Comment, $"{review}\n\n{mark}");
    Console.WriteLine($"reviewed #{number} at {current.HeadSha[..7]}");
}

[IntoChat.Signal("github.pr.opened")]
internal sealed record GitHubPrOpened(string Repository, int Number, string HeadSha, bool IsDraft) : Signal;

[IntoChat.Signal("github.pr.synchronized")]
internal sealed record GitHubPrSynchronized(string Repository, int Number, string HeadSha, bool IsDraft) : Signal;

[IntoChat.Signal("github.pr.ready-for-review")]
internal sealed record GitHubPrReadyForReview(string Repository, int Number, string HeadSha) : Signal;

internal sealed record GitHubReviewItem(string Body);

internal sealed record GitHubPullRequestState(string RepositoryId, string Title, string HeadSha, bool IsOpen, bool IsDraft, GitHubReviewItem[] Reviews);

internal enum GitHubReviewVerdict { Comment, Approve, RequestChanges }

[NeuronAlias("github.pull-request"), DefaultNeuronType("github.pull-request")]
internal interface IGitHubPullRequest
{
    Task<GitHubPullRequestState> State(CancellationToken ct = default);
    Task<string> Diff(CancellationToken ct = default);
    Task SubmitReview(GitHubReviewVerdict verdict, string body, CancellationToken ct = default);
}
