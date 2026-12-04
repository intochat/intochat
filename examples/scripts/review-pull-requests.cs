#:project ../../src/IntoChat.OS.Client/IntoChat.OS.Client.csproj
#:project ../../src/Modules/Plugins/Contracts/IntoChat.OS.Modules.Plugins.Contracts.csproj
#:property PublishAot=false
using IntoChat.OS.Client;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

// When a pull request opens or gets a new push, an agent reviews its diff and the review is posted on the pull request once.
const string Repository = "connection/github/main";                               // your GitHub connection
var model = Environment.GetEnvironmentVariable("REVIEW_MODEL") ?? "deepseek/deepseek-v4.1-flash";   // "" = the brain's default
using var brain = new Brain("pr-review");
var repo = brain.Get<IRepository>(Repository);

await foreach (var e in brain.On<PullRequestChanged>())
{
    var pr = e.Signal;
    if (!e.Publisher.EndsWith(Repository, StringComparison.Ordinal) || pr.IsDraft || pr.Kind is not (PullRequestKind.Opened or PullRequestKind.Updated or PullRequestKind.ReadyForReview)) { continue; }
    var current = (await repo.ReadPullRequest(new(pr.Number))).Snapshot;
    if (!current.IsOpen || current.IsDraft || current.HeadSha != pr.HeadSha) { continue; }   // closed, or a newer push will come

    var read = await repo.ReadReviewEvidence(new(current));
    if (read.Evidence is not { } evidence) { continue; }                          // changed while reading: its next event comes
    var mark = $"<!-- intochat review {current.HeadSha} -->";                      // one review per head commit
    if (evidence.ReviewComments is not { } posted) { throw new InvalidOperationException($"Cannot see #{pr.Number}'s reviews; not posting."); }
    if (posted.Any(review => review.Body.Contains(mark, StringComparison.Ordinal))) { continue; }   // posted before a crash

    var review = await brain.Get<IAgentAsk>($"review-{current.RepositoryId}-{pr.Number}-{current.HeadSha}")   // same head, same answer
        .Ask("You review pull requests. List concrete problems in the diff, most important first. Be brief.", $"#{pr.Number} {current.Title}\n\n{evidence.Text}", model);
    await repo.SubmitReview(new(pr.Number, current.HeadSha, ReviewVerdict.Comment, $"{review}\n\n{mark}", []));
    Console.WriteLine($"reviewed #{pr.Number} at {current.HeadSha[..7]}");
}
