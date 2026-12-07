using System.Collections.Concurrent;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

namespace IntoChat.OS.Tests.Support.Fakes.GitHub;

public sealed class InMemoryGitHubInboundState
{
    public ConcurrentDictionary<int, GitHubIssueState> Issues { get; } = new();
    public ConcurrentDictionary<int, GitHubPrState> PullRequests { get; } = new();
    public DateTimeOffset? FixedNow { get; init; }
    private long _nextCommentId = 5000;
    public long NextCommentId() => Interlocked.Increment(ref _nextCommentId);
}

[Neuron("github")]
public sealed class FakeGitHubInbound(InMemoryGitHubInboundState state) : Neuron, IGitHubInbound
{
    Task<GitHubRepository?> IGitHubInbound.Coordinates()
        => Task.FromResult<GitHubRepository?>(new GitHubRepository(GitHubTwinSupport.DefaultConnectionKey, 1, 1, 1001, "intochat", "os"));

    Task<WebhookOutcome> IGitHubInbound.AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken) => throw new NotSupportedException();
    Task<bool> IGitHubInbound.AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken) => throw new NotSupportedException();
    Task IGitHubInbound.RefreshHook(bool force) => Task.CompletedTask;
    Task<bool> IGitHubInbound.RebindMcp() => Task.FromResult(false);
    Task IGitHubInbound.Revoke(string reason) => Task.CompletedTask;

    Task<GitHubTwinResult> IGitHubInbound.Query(GitHubTwinOp op, CancellationToken ct) => Task.FromResult(op.Kind switch
    {
        GitHubTwinOpKind.GetDefaultBranch => new GitHubTwinResult(Text: "main"),
        GitHubTwinOpKind.ListOpenIssues => new GitHubTwinResult(IssueSummaries: []),
        GitHubTwinOpKind.ListOpenPullRequests => new GitHubTwinResult(PrSummaries: []),
        GitHubTwinOpKind.GetIssue => new GitHubTwinResult(Issue: state.Issues[op.Number]),
        GitHubTwinOpKind.GetPullRequest => new GitHubTwinResult(PullRequest: state.PullRequests[op.Number]),
        GitHubTwinOpKind.GetPullRequestDiff => new GitHubTwinResult(Text: "diff --git a/x b/x"),
        _ => throw new NotSupportedException($"Unsupported query {op.Kind}"),
    });

    Task<GitHubTwinResult> IGitHubInbound.Mutate(GitHubTwinOp op, CancellationToken ct)
    {
        var now = state.FixedNow ?? DateTimeOffset.UtcNow;
        switch (op.Kind)
        {
            case GitHubTwinOpKind.CreateIssue:
                var issue = new GitHubIssueState
                {
                    RepositoryId = 1001,
                    Repository = "intochat/os",
                    Number = 42,
                    Title = op.TextA ?? "",
                    Body = op.TextB ?? "",
                    FencedBody = op.TextB ?? "",
                    Url = "https://github.com/intochat/os/issues/42",
                    IsOpen = true,
                    Author = "owner",
                    Labels = op.Items ?? [],
                    Assignees = op.SecondaryItems ?? [],
                    CreatedAt = now,
                    UpdatedAt = now,
                    ObservedAt = now,
                    Revision = "rev-1",
                };
                state.Issues[42] = issue;
                return Task.FromResult(new GitHubTwinResult(Issue: issue));
            case GitHubTwinOpKind.CommentOnIssue:
                var icId = state.NextCommentId();
                return Task.FromResult(new GitHubTwinResult(Comment: new GitHubComment(icId, "owner", op.TextA ?? "", op.TextA ?? "", $"https://github.com/intochat/os/issues/{op.Number}#issuecomment-{icId}", now)));
            case GitHubTwinOpKind.AddIssueLabels:
                return Task.FromResult(new GitHubTwinResult(Texts: op.Items ?? []));
            case GitHubTwinOpKind.RemoveIssueLabel:
                return Task.FromResult(new GitHubTwinResult(Texts: []));
            case GitHubTwinOpKind.AssignIssue:
                return Task.FromResult(new GitHubTwinResult(Texts: op.Items ?? []));
            case GitHubTwinOpKind.CreatePullRequest:
                var pr = new GitHubPrState
                {
                    RepositoryId = 1001,
                    Repository = "intochat/os",
                    Number = 7,
                    Title = op.TextA ?? "",
                    Body = op.TextD ?? "",
                    FencedBody = op.TextD ?? "",
                    Url = "https://github.com/intochat/os/pull/7",
                    IsOpen = true,
                    IsDraft = op.Flag,
                    Author = "owner",
                    HeadBranch = op.TextB ?? "",
                    BaseBranch = op.TextC ?? "main",
                    HeadSha = "head-sha-7",
                    BaseSha = "base-sha-7",
                    CreatedAt = now,
                    UpdatedAt = now,
                    ObservedAt = now,
                    Revision = "rev-pr-7",
                };
                state.PullRequests[7] = pr;
                return Task.FromResult(new GitHubTwinResult(PullRequest: pr));
            case GitHubTwinOpKind.PushBranch:
                return Task.FromResult(new GitHubTwinResult());
            case GitHubTwinOpKind.CommentOnPullRequest:
                var pcId = state.NextCommentId();
                return Task.FromResult(new GitHubTwinResult(Comment: new GitHubComment(pcId, "owner", op.TextA ?? "", op.TextA ?? "", $"https://github.com/intochat/os/pull/{op.Number}#issuecomment-{pcId}", now)));
            case GitHubTwinOpKind.ReplyToReviewComment:
                var rcId = state.NextCommentId();
                return Task.FromResult(new GitHubTwinResult(Comment: new GitHubComment(rcId, "owner", op.TextA ?? "", op.TextA ?? "", $"https://github.com/intochat/os/pull/{op.Number}#discussion_r{rcId}", now)));
            case GitHubTwinOpKind.MarkPullRequestReadyForReview:
                if (state.PullRequests.TryGetValue(op.Number, out var draftPr)) { state.PullRequests[op.Number] = draftPr with { IsDraft = false }; }
                return Task.FromResult(new GitHubTwinResult());
            case GitHubTwinOpKind.MergePullRequest:
                return Task.FromResult(new GitHubTwinResult(Text: "merge-sha-7"));
            case GitHubTwinOpKind.ClosePullRequest:
                if (state.PullRequests.TryGetValue(op.Number, out var openPr)) { state.PullRequests[op.Number] = openPr with { IsOpen = false }; }
                return Task.FromResult(new GitHubTwinResult());
            default:
                throw new NotSupportedException($"Unsupported mutation {op.Kind}");
        }
    }
}
