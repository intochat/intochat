using GitHub.Software.GitHub.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;

namespace GitHub.Software.GitHub.Internal;

[GenerateSerializer]
internal sealed class GitHubRepoState
{
    [Id(0)] public HashSet<int> SeenPrNumbers { get; set; } = [];
}

[GenerateSerializer]
internal sealed class GitHubPrState
{
    [Id(0)] public string? LastVerdict { get; set; }
    [Id(1)] public string? LastReviewBody { get; set; }
}

[GenerateSerializer]
internal sealed class GitHubIssueState
{
    [Id(0)] public int CommentCount { get; set; }
}

[GrainType(IGitHubRepo.TypeName)]
internal sealed class GitHubRepo(
    [PersistentState("github-repo", "brain-state")] IPersistentState<GitHubRepoState> state,
    GitHubApiClient api)
    : Neuron<GitHubRepoState>(state), IGitHubRepo
{
    public async Task<int> SyncAsync(CancellationToken ct = default)
    {
        var prs = await api.ListOpenPullRequestsAsync(Id.Key, ct);
        var emitted = 0;
        foreach (var pr in prs)
        {
            if (State.SeenPrNumbers.Add(pr.Number))
            {
                var signal = new GitHubPrOpened(Id.Key, pr.Number, pr.Title, pr.Author, pr.HeadSha);
                await Emit(signal, ct);
                if (Services.GetService<IGrainSignalSink>() is { } sink)
                {
                    await sink.PublishAsync(Id, signal, ephemeral: false, ct);
                }

                emitted++;
            }
        }

        await Store(State);
        return emitted;
    }

    public Task<int[]> KnownPullRequestsAsync(CancellationToken ct = default)
        => Task.FromResult(State.SeenPrNumbers.OrderBy(static n => n).ToArray());
}

[GrainType(IGitHubPullRequest.TypeName)]
internal sealed class GitHubPullRequest(
    [PersistentState("github-pr", "brain-state")] IPersistentState<GitHubPrState> state,
    GitHubApiClient api)
    : Neuron<GitHubPrState>(state), IGitHubPullRequest
{
    public async Task SubmitReviewAsync(string verdict, string body, CancellationToken ct = default)
    {
        await api.SubmitPullRequestReviewAsync(Id.Key, verdict, body, ct);
        State.LastVerdict = verdict;
        State.LastReviewBody = body;
        await Store(State);

        var signal = new GitHubPrReviewed(Id.Key, 0, verdict, body);
        await Emit(signal, ct);
        if (Services.GetService<IGrainSignalSink>() is { } sink)
        {
            await sink.PublishAsync(Id, signal, ephemeral: false, ct);
        }
    }

    public Task<string?> LastVerdictAsync(CancellationToken ct = default)
        => Task.FromResult(State.LastVerdict);
}

[GrainType(IGitHubIssue.TypeName)]
internal sealed class GitHubIssue(
    [PersistentState("github-issue", "brain-state")] IPersistentState<GitHubIssueState> state,
    GitHubApiClient api)
    : Neuron<GitHubIssueState>(state), IGitHubIssue
{
    public async Task<GitHubIssueSummary> PostCommentAsync(string body, CancellationToken ct = default)
    {
        var summary = await api.PostIssueCommentAsync(Id.Key, body, ct);
        State.CommentCount++;
        await Store(State);
        return summary;
    }
}
