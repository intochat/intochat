using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[Neuron("github.pr", State = "github-pr")]
internal sealed class GitHubPullRequestNeuron : Neuron<GitHubPrState>, IGitHubPullRequest, IGitHubPullRequestSync
{
    private bool _reviewsMayBeStale;

    public new async Task<GitHubPrState> State(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await EnsureHydratedAsync(ct).ConfigureAwait(true);
    }

    public async Task<string> Diff(CancellationToken ct = default)
    {
        var (_, current, connection) = await ResolveHydratedAsync(ct).ConfigureAwait(true);
        return (await connection.Query(new(GitHubTwinOpKind.GetPullRequestDiff, PrState: current), ct).ConfigureAwait(true)).Text ?? "";
    }

    public Task<GitHubComment> Comment(string body, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        return RecordCommentAsync(num => new(GitHubTwinOpKind.CommentOnPullRequest, Number: num, TextA: body.Trim()), ct);
    }

    public async Task ReplyToReviewComment(long commentId, string body, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(commentId, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        _ = await RecordCommentAsync(num => new(GitHubTwinOpKind.ReplyToReviewComment, Number: num, CommentId: commentId, TextA: body.Trim()), ct).ConfigureAwait(true);
    }

    private async Task<GitHubComment> RecordCommentAsync(Func<int, GitHubTwinOp> buildOp, CancellationToken ct)
    {
        var (number, current, connection) = await ResolveHydratedAsync(ct).ConfigureAwait(true);
        var comment = (await connection.Mutate(buildOp(number), ct).ConfigureAwait(true)).Comment!;
        var eventId = GitHubTwinEvents.PrCommented(comment.Id);
        var next = current with
        {
            Comments = GitHubTwinEvents.MergeComment(current.Comments, comment),
            UpdatedAt = comment.CreatedAt,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
        };
        await Save(next, BuildPrSignal(next, "commented", comment.Author, eventId, comment: comment)!).ConfigureAwait(true);
        return comment;
    }

    public async Task<GitHubReview> SubmitReview(
        GitHubReviewVerdict verdict,
        string body,
        GitHubInlineComment[]? comments = null,
        CancellationToken ct = default)
    {
        var (number, current, connection) = await ResolveHydratedAsync(ct).ConfigureAwait(true);
        _reviewsMayBeStale = true;
        var review = (await connection.Mutate(
            new(GitHubTwinOpKind.SubmitReview, Number: number, TextA: current.HeadSha, Verdict: verdict, TextB: body, InlineComments: comments),
            ct).ConfigureAwait(true)).Review!;

        var eventId = GitHubTwinEvents.PrReviewed(review.Id);
        var next = current with
        {
            Reviews = GitHubTwinEvents.MergeReview(current.Reviews, review),
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
        };

        await Save(next, BuildPrSignal(next, "reviewed", review.Author, eventId, review: review)!).ConfigureAwait(true);
        _reviewsMayBeStale = false;
        return review;
    }

    public async Task MarkReadyForReview(CancellationToken ct = default)
    {
        var (number, current, connection) = await ResolveHydratedAsync(ct).ConfigureAwait(true);
        await connection.Mutate(new(GitHubTwinOpKind.MarkPullRequestReadyForReview, Number: number), ct).ConfigureAwait(true);

        var eventId = GitHubTwinEvents.PrReady(number, current.HeadSha);
        var next = current with
        {
            IsDraft = false,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
        };

        await Save(next, BuildPrSignal(next, "ready_for_review", CallerName(), eventId)!).ConfigureAwait(true);
        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertPrSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task Merge(GitHubMergeMethod method = GitHubMergeMethod.Squash, string? expectedHeadSha = null, CancellationToken ct = default)
    {
        RequireMergeProvenance();
        ct.ThrowIfCancellationRequested();

        var (slug, number) = ParseKey();
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var latest = (await connection.Query(new(GitHubTwinOpKind.GetPullRequest, Number: number), ct).ConfigureAwait(true)).PullRequest!;
        if (!string.IsNullOrWhiteSpace(expectedHeadSha)
            && !string.Equals(latest.HeadSha, expectedHeadSha.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Remote branch HEAD SHA '{latest.HeadSha}' does not match expected HEAD SHA '{expectedHeadSha}'.");
        }

        var targetSha = string.IsNullOrWhiteSpace(expectedHeadSha) ? latest.HeadSha : expectedHeadSha.Trim();
        var mergeSha = (await connection.Mutate(new(GitHubTwinOpKind.MergePullRequest, Number: number, MergeMethod: method, TextA: targetSha), ct).ConfigureAwait(true)).Text!;

        var eventId = GitHubTwinEvents.PrMerged(number);
        var next = latest with
        {
            IsOpen = false,
            Merged = true,
            MergeSha = mergeSha,
            Comments = base.State.Comments.Length > 0 ? base.State.Comments : latest.Comments,
            Reviews = base.State.Reviews.Length > 0 ? base.State.Reviews : latest.Reviews,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(base.State.SeenEventIds, eventId),
        };

        await Save(next, BuildPrSignal(next, "merged", CallerName(), eventId, targetSha: targetSha)!).ConfigureAwait(true);
        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertPrSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task Close(CancellationToken ct = default)
    {
        var (number, current, connection) = await ResolveHydratedAsync(ct).ConfigureAwait(true);
        await connection.Mutate(new(GitHubTwinOpKind.ClosePullRequest, Number: number), ct).ConfigureAwait(true);

        var eventId = GitHubTwinEvents.PrClosed(number);
        var next = current with
        {
            IsOpen = false,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(
                current.SeenEventIds,
                eventId,
                GitHubTwinEvents.PrOpened(number),
                GitHubTwinEvents.PrReopened(number)),
        };

        await Save(next, BuildPrSignal(next, "closed", CallerName(), eventId)!).ConfigureAwait(true);
        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertPrSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task ApplyOutboundCreated(GitHubPrState created, string eventId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(created);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);

        var merged = created with
        {
            Comments = base.State.Comments,
            Reviews = base.State.Reviews,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(base.State.SeenEventIds, eventId),
        };

        if (GitHubTwinEvents.HasSeen(base.State.SeenEventIds, eventId))
        {
            await Store(merged).ConfigureAwait(true);
            return;
        }

        await Save(merged, BuildPrSignal(merged, "opened", merged.Author, eventId)!).ConfigureAwait(true);
    }

    public async Task ApplyInbound(
        GitHubPrState snapshot,
        string? eventId,
        string eventKind,
        string actor,
        GitHubReview? review,
        GitHubComment? comment,
        string? requestedReviewer,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var seen = base.State.SeenEventIds;
        string[] clearIds = eventKind switch
        {
            "merged" or "closed" => [GitHubTwinEvents.PrOpened(snapshot.Number), GitHubTwinEvents.PrReopened(snapshot.Number)],
            "reopened" => [GitHubTwinEvents.PrClosed(snapshot.Number)],
            "converted_to_draft" => [GitHubTwinEvents.PrReady(snapshot.Number, snapshot.HeadSha)],
            _ => [],
        };

        var comments = comment is not null
            ? GitHubTwinEvents.MergeComment(base.State.Comments.Length > 0 ? base.State.Comments : snapshot.Comments, comment)
            : (snapshot.Comments.Length > 0 ? snapshot.Comments : base.State.Comments);
        var reviews = review is not null
            ? GitHubTwinEvents.MergeReview(base.State.Reviews.Length > 0 ? base.State.Reviews : snapshot.Reviews, review)
            : (snapshot.Reviews.Length > 0 ? snapshot.Reviews : base.State.Reviews);
        var requested = !string.IsNullOrWhiteSpace(requestedReviewer)
            ? snapshot.RequestedReviewers.Append(requestedReviewer.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : snapshot.RequestedReviewers;

        var merged = snapshot with
        {
            Comments = comments,
            Reviews = reviews,
            RequestedReviewers = requested,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = seen,
        };

        if (string.IsNullOrWhiteSpace(eventId) || GitHubTwinEvents.HasSeen(seen, eventId))
        {
            await Store(merged).ConfigureAwait(true);
            return;
        }

        var next = merged with { SeenEventIds = GitHubTwinEvents.RecordSeen(seen, eventId, clearIds) };
        if (BuildPrSignal(merged, eventKind, actor, eventId, review, comment) is not { } signal)
        {
            await Store(next).ConfigureAwait(true);
            return;
        }

        await Save(next, signal).ConfigureAwait(true);
    }

    private static Signal? BuildPrSignal(
        GitHubPrState state,
        string eventKind,
        string actor,
        string eventId,
        GitHubReview? review = null,
        GitHubComment? comment = null,
        string? targetSha = null) => eventKind switch
        {
            "opened" or "reopened" => new GitHubPrOpened(state.Repository, state.Number, state.Title, state.Url, state.HeadSha, state.BaseBranch, state.Author, state.IsDraft, eventId),
            "synchronized" => new GitHubPrSynchronized(state.Repository, state.Number, state.HeadSha, state.Title, state.Url, state.IsDraft, eventId),
            "reviewed" when review is not null => new GitHubPrReviewed(state.Repository, state.Number, review.Id, review.Verdict, review.Author, review.HeadSha, state.Title, state.Url, eventId),
            "checks_changed" => new GitHubPrChecksChanged(state.Repository, state.Number, state.HeadSha, state.CiStatus, state.Title, state.Url, eventId),
            "commented" when comment is not null => new GitHubIssueCommented(state.Repository, state.Number, comment.Id, comment.Url, comment.Author, state.Title, state.Url, eventId),
            "merged" => new GitHubPrMerged(state.Repository, state.Number, state.MergeSha ?? state.HeadSha, targetSha ?? state.HeadSha, actor, state.Title, state.Url, eventId),
            "ready_for_review" => new GitHubPrReadyForReview(state.Repository, state.Number, state.HeadSha, state.Title, state.Url, actor, eventId),
            "closed" => new GitHubPrClosed(state.Repository, state.Number, state.Title, state.Url, actor, eventId),
            _ => null,
        };

    private async Task<(int Number, GitHubPrState Current, IGitHubInbound Connection)> ResolveHydratedAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        return (number, current, connection);
    }

    private async Task<GitHubPrState> EnsureHydratedAsync(CancellationToken ct)
    {
        if (base.State.Number > 0 && !_reviewsMayBeStale) { return base.State; }

        var (slug, number) = ParseKey();
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var fetched = (await connection.Query(new(GitHubTwinOpKind.GetPullRequest, Number: number), ct).ConfigureAwait(true)).PullRequest!;
        var reviews = base.State.Reviews;
        foreach (var review in fetched.Reviews)
        {
            reviews = GitHubTwinEvents.MergeReview(reviews, review);
        }

        var next = fetched with
        {
            Comments = base.State.Comments.Length > 0 ? base.State.Comments : fetched.Comments,
            Reviews = reviews,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = base.State.SeenEventIds,
        };
        await Store(next).ConfigureAwait(true);
        _reviewsMayBeStale = false;
        return next;
    }

    private (string Repository, int Number) ParseKey()
    {
        if (!GitHubPullRequestKey.TryParse(Id.Key, out var owner, out var repo, out var number))
        {
            throw new InvalidOperationException($"Invalid GitHub pull request key '{Id.Key}'. Expected '{{owner}}/{{repo}}#{{number}}'.");
        }

        return ($"{owner}/{repo}", number);
    }

    private void RequireMergeProvenance()
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("Caller is not authenticated or stamped.");
        if (caller.Actor is Actor.Person or Actor.Kernel) { return; }

        throw new UnauthorizedAccessException(
            $"Caller {caller.Actor.GetType().Name} (for {CallerRules.ActsFor(caller)}) is not authorized to merge pull requests on {Id.Key}.");
    }

    private string CallerName() => Context.Caller?.For?.Principal ?? Context.Caller?.Actor.GetType().Name ?? "";
}
