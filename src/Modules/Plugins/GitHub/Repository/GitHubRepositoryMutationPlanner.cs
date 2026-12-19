using System.Globalization;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed record GitHubMutationPlan(
    bool IssueWrite,
    string Action,
    Dictionary<string, string> Facts,
    Func<GitHubRepository, CancellationToken, Task<GitHubTwinResult>> Work);

internal static class GitHubRepositoryMutationPlanner
{
    public static GitHubMutationPlan Plan(IGitHubRepositorySource source, string repositoryFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.CreateIssue or GitHubTwinOpKind.CommentOnIssue or GitHubTwinOpKind.EditIssue
            or GitHubTwinOpKind.AddIssueLabels or GitHubTwinOpKind.RemoveIssueLabel or GitHubTwinOpKind.AssignIssue
            or GitHubTwinOpKind.SetIssueOpenState => PlanIssueMutation(source, repositoryFact, op),
        _ => PlanPullRequestMutation(source, repositoryFact, op),
    };

    private static GitHubMutationPlan PlanIssueMutation(IGitHubRepositorySource source, string repoFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.CreateIssue or GitHubTwinOpKind.CommentOnIssue or GitHubTwinOpKind.EditIssue
            => PlanIssueContentMutation(source, repoFact, op),
        GitHubTwinOpKind.AddIssueLabels or GitHubTwinOpKind.RemoveIssueLabel
            or GitHubTwinOpKind.AssignIssue or GitHubTwinOpKind.SetIssueOpenState
            => PlanIssueTagOrStateMutation(source, repoFact, op),
        _ => throw new ArgumentOutOfRangeException(nameof(op), op.Kind, "Unsupported GitHub issue mutation."),
    };

    private static GitHubMutationPlan PlanIssueContentMutation(IGitHubRepositorySource source, string repoFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.CreateIssue => RequireText(op.TextA, () => new(true, "github.issue.create", RepoFacts(repoFact, key: "Title", value: op.TextA!.Trim()),
            async (r, t) => new(Issue: await source.CreateIssueAsync(r, op.TextA!, op.TextB ?? "", op.Items, op.SecondaryItems, t).ConfigureAwait(true)))),
        GitHubTwinOpKind.CommentOnIssue => RequireNumberAndText(op.Number, op.TextA, () => new(true, "github.issue.comment", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Comment: await source.CommentOnIssueAsync(r, op.Number, op.TextA!, t).ConfigureAwait(true)))),
        _ => RequireNumber(op.Number, () => new(true, "github.issue.edit", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Issue: await source.EditIssueAsync(r, op.Number, op.TextA, op.TextB, t).ConfigureAwait(true)))),
    };

    private static GitHubMutationPlan PlanIssueTagOrStateMutation(IGitHubRepositorySource source, string repoFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.AddIssueLabels => RequireNumberAndItems(op.Number, op.Items, () => new(true, "github.issue.label", RepoFacts(repoFact, op.Number, "Labels", string.Join(",", op.Items!)),
            async (r, t) => new(Texts: await source.AddIssueLabelsAsync(r, op.Number, op.Items!, t).ConfigureAwait(true)))),
        GitHubTwinOpKind.RemoveIssueLabel => RequireNumberAndText(op.Number, op.TextA, () => new(true, "github.issue.label", RepoFacts(repoFact, op.Number, "Label", op.TextA!.Trim()),
            async (r, t) => new(Texts: await source.RemoveIssueLabelAsync(r, op.Number, op.TextA!, t).ConfigureAwait(true)))),
        GitHubTwinOpKind.AssignIssue => RequireNumberAndItems(op.Number, op.Items, () => new(true, "github.issue.assign", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Texts: await source.AssignIssueAsync(r, op.Number, op.Items!, t).ConfigureAwait(true)))),
        _ => RequireNumber(op.Number, () => new(true, op.Flag ? "github.issue.reopen" : "github.issue.close", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Issue: await source.SetIssueOpenStateAsync(r, op.Number, op.Flag, t).ConfigureAwait(true)))),
    };

    private static GitHubMutationPlan PlanPullRequestMutation(IGitHubRepositorySource source, string repoFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.CreatePullRequest or GitHubTwinOpKind.PushBranch
            or GitHubTwinOpKind.MarkPullRequestReadyForReview or GitHubTwinOpKind.MergePullRequest or GitHubTwinOpKind.ClosePullRequest
            => PlanPullRequestBranchOrLifecycle(source, repoFact, op),
        GitHubTwinOpKind.CommentOnPullRequest or GitHubTwinOpKind.ReplyToReviewComment or GitHubTwinOpKind.SubmitReview
            => PlanPullRequestFeedback(source, repoFact, op),
        _ => throw new ArgumentOutOfRangeException(nameof(op), op.Kind, "Unsupported GitHub mutation."),
    };

    private static GitHubMutationPlan PlanPullRequestBranchOrLifecycle(IGitHubRepositorySource source, string repoFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.CreatePullRequest => RequireTwoTexts(op.TextA, op.TextB, () => new(false, "github.pull-request.create", RepoFacts(repoFact, key: "Branch", value: op.TextB!),
            async (r, t) => new(PullRequest: await source.CreatePullRequestAsync(r, op.TextA!, op.TextB!, op.TextC ?? "main", op.TextD ?? "", op.Flag, t).ConfigureAwait(true)))),
        GitHubTwinOpKind.PushBranch => RequireTwoTexts(op.TextA, op.TextB, () => new(false, "github.branch.push", RepoFacts(repoFact, key: "Branch", value: op.TextA!),
            async (r, t) => { await source.PushBranchAsync(r, op.TextA!, op.TextB!, t).ConfigureAwait(true); return new(); })),
        GitHubTwinOpKind.MarkPullRequestReadyForReview => RequireNumber(op.Number, () => new(false, "github.pull-request.ready", RepoFacts(repoFact, op.Number),
            async (r, t) => { await source.MarkPullRequestReadyForReviewAsync(r, op.Number, t).ConfigureAwait(true); return new(); })),
        GitHubTwinOpKind.MergePullRequest => RequireNumberAndText(op.Number, op.TextA, () => new(false, "github.pull-request.merge", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Text: await source.MergePullRequestAsync(r, op.Number, op.MergeMethod, op.TextA!, t).ConfigureAwait(true)))),
        _ => RequireNumber(op.Number, () => new(false, "github.pull-request.close", RepoFacts(repoFact, op.Number),
            async (r, t) => { await source.ClosePullRequestAsync(r, op.Number, t).ConfigureAwait(true); return new(); })),
    };

    private static GitHubMutationPlan PlanPullRequestFeedback(IGitHubRepositorySource source, string repoFact, GitHubTwinOp op) => op.Kind switch
    {
        GitHubTwinOpKind.CommentOnPullRequest => RequireNumberAndText(op.Number, op.TextA, () => new(false, "github.issue.comment", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Comment: await source.CommentOnPullRequestAsync(r, op.Number, op.TextA!, t).ConfigureAwait(true)))),
        GitHubTwinOpKind.ReplyToReviewComment => RequireReplyInputs(op, () => new(false, "github.review.reply", RepoFacts(repoFact, op.Number),
            async (r, t) => new(Comment: await source.ReplyToReviewCommentAsync(r, op.Number, op.CommentId, op.TextA!, t).ConfigureAwait(true)))),
        _ => RequireNumberAndText(op.Number, op.TextA, () => new(false, "github.review.submit", RepoFacts(repoFact, op.Number, "Verdict", op.Verdict.ToString()),
            async (r, t) => new(Review: await source.SubmitReviewAsync(r, op.Number, op.TextA!, op.Verdict, op.TextB ?? "", op.InlineComments, t).ConfigureAwait(true)))),
    };

    private static GitHubMutationPlan RequireNumber(int number, Func<GitHubMutationPlan> create)
    { ArgumentOutOfRangeException.ThrowIfLessThan(number, 1); return create(); }
    private static GitHubMutationPlan RequireText(string? text, Func<GitHubMutationPlan> create)
    { ArgumentException.ThrowIfNullOrWhiteSpace(text); return create(); }
    private static GitHubMutationPlan RequireTwoTexts(string? textA, string? textB, Func<GitHubMutationPlan> create)
    { ArgumentException.ThrowIfNullOrWhiteSpace(textA); ArgumentException.ThrowIfNullOrWhiteSpace(textB); return create(); }
    private static GitHubMutationPlan RequireNumberAndText(int number, string? text, Func<GitHubMutationPlan> create)
    { ArgumentOutOfRangeException.ThrowIfLessThan(number, 1); ArgumentException.ThrowIfNullOrWhiteSpace(text); return create(); }
    private static GitHubMutationPlan RequireNumberAndItems(int number, string[]? items, Func<GitHubMutationPlan> create)
    { ArgumentOutOfRangeException.ThrowIfLessThan(number, 1); ArgumentNullException.ThrowIfNull(items); return create(); }
    private static GitHubMutationPlan RequireReplyInputs(GitHubTwinOp op, Func<GitHubMutationPlan> create)
    { ArgumentOutOfRangeException.ThrowIfLessThan(op.Number, 1); ArgumentOutOfRangeException.ThrowIfLessThan(op.CommentId, 1); ArgumentException.ThrowIfNullOrWhiteSpace(op.TextA); return create(); }

    private static Dictionary<string, string> RepoFacts(string repositoryFact, int? number = null, string? key = null, string? value = null)
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal) { ["Repository"] = repositoryFact };
        if (number is { } n) { facts["Number"] = n.ToString(CultureInfo.InvariantCulture); }
        if (key is not null && value is not null) { facts[key] = value; }
        return facts;
    }
}
