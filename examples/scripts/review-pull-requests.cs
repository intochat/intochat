#:project ../../src/IntoChat.OS.Client/IntoChat.OS.Client.csproj
#:project ../../src/Modules/Plugins/Contracts/IntoChat.OS.Modules.Plugins.Contracts.csproj
#:property PublishAot=false
using IntoChat.OS.Client;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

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

    var pr = brain.Get<IGitHubPullRequest>(GitHubPullRequestKey.Of(repository, number));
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
