using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[Neuron("github.issue", State = "github-issue")]
internal sealed class GitHubIssueNeuron : Neuron<GitHubIssueState>, IGitHubIssue, IGitHubIssueSync
{
    public new async Task<GitHubIssueState> State(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return await EnsureHydratedAsync(ct).ConfigureAwait(true);
    }

    public async Task<GitHubComment> Comment(string body, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        ct.ThrowIfCancellationRequested();

        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var comment = await connection.ExecuteCommentOnIssue(number, body.Trim(), ct).ConfigureAwait(true);

        var eventId = GitHubTwinEvents.IssueCommented(comment.Id);
        var next = current with
        {
            Comments = GitHubTwinEvents.MergeComment(current.Comments, comment),
            CommentCount = Math.Max(current.CommentCount + 1, current.Comments.Length + 1),
            UpdatedAt = comment.CreatedAt,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
        };

        await Save(next, new GitHubIssueCommented(
            next.Repository,
            next.Number,
            comment.Id,
            comment.Url,
            comment.Author,
            next.Title,
            next.Url,
            eventId)).ConfigureAwait(true);

        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
        return comment;
    }

    public async Task Edit(string? title = null, string? body = null, CancellationToken ct = default)
    {
        if (title is null && body is null)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var updated = await connection.ExecuteEditIssue(number, title, body, ct).ConfigureAwait(true);

        var eventId = GitHubTwinEvents.IssueEdited(number, updated.Title, updated.Body);
        var next = updated with
        {
            Comments = current.Comments,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
        };

        await Save(next, new GitHubIssueEdited(
            next.Repository,
            next.Number,
            next.Title,
            next.Url,
            CallerName(),
            eventId)).ConfigureAwait(true);

        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task AddLabels(string[] labels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var normalized = labels.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length == 0)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var applied = await connection.ExecuteAddIssueLabels(number, normalized, ct).ConfigureAwait(true);

        var labelEventIds = normalized.Select(l => GitHubTwinEvents.IssueLabeled(number, l)).ToArray();
        var primaryEventId = labelEventIds[0];
        var next = current with
        {
            Labels = applied,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeenMany(current.SeenEventIds, labelEventIds),
        };

        await Save(next, new GitHubIssueLabeled(
            next.Repository,
            next.Number,
            applied,
            CallerName(),
            next.Title,
            next.Url,
            primaryEventId)).ConfigureAwait(true);

        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task RemoveLabel(string label, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        ct.ThrowIfCancellationRequested();

        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var remaining = await connection.ExecuteRemoveIssueLabel(number, label.Trim(), ct).ConfigureAwait(true);

        var next = current with
        {
            Labels = remaining,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.ClearSeen(current.SeenEventIds, GitHubTwinEvents.IssueLabeled(number, label)),
        };

        await Store(next).ConfigureAwait(true);
        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task Assign(string[] logins, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(logins);
        var normalized = logins.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length == 0)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var assignees = await connection.ExecuteAssignIssue(number, normalized, ct).ConfigureAwait(true);

        var next = current with
        {
            Assignees = assignees,
            ObservedAt = Context.Time.GetUtcNow(),
        };

        await Store(next).ConfigureAwait(true);
        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task Close(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var closed = await connection.ExecuteSetIssueOpenState(number, open: false, ct).ConfigureAwait(true);

        var eventId = GitHubTwinEvents.IssueClosed(number);
        var next = closed with
        {
            Comments = current.Comments,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(
                current.SeenEventIds,
                eventId,
                GitHubTwinEvents.IssueOpened(number),
                GitHubTwinEvents.IssueReopened(number)),
        };

        await Save(next, new GitHubIssueClosed(
            next.Repository,
            next.Number,
            next.Title,
            next.Url,
            CallerName(),
            eventId)).ConfigureAwait(true);

        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task Reopen(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var reopened = await connection.ExecuteSetIssueOpenState(number, open: true, ct).ConfigureAwait(true);

        var eventId = GitHubTwinEvents.IssueReopened(number);
        var next = reopened with
        {
            Comments = current.Comments,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(
                current.SeenEventIds,
                eventId,
                GitHubTwinEvents.IssueClosed(number)),
        };

        await Save(next, new GitHubIssueOpened(
            next.Repository,
            next.Number,
            next.Title,
            next.Url,
            next.Author,
            next.Labels,
            eventId)).ConfigureAwait(true);

        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
    }

    public async Task ApplyOutboundCreated(GitHubIssueState created, string eventId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(created);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);

        var merged = created with
        {
            Comments = base.State.Comments,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = GitHubTwinEvents.RecordSeen(base.State.SeenEventIds, eventId),
        };

        if (GitHubTwinEvents.HasSeen(base.State.SeenEventIds, eventId))
        {
            await Store(merged).ConfigureAwait(true);
            return;
        }

        await Save(merged, new GitHubIssueOpened(
            merged.Repository,
            merged.Number,
            merged.Title,
            merged.Url,
            merged.Author,
            merged.Labels,
            eventId)).ConfigureAwait(true);
    }

    public async Task ApplyInbound(
        GitHubIssueState snapshot,
        string? eventId,
        string action,
        string actor,
        GitHubComment? comment,
        string[]? addedLabels,
        string? removedLabel,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var seen = base.State.SeenEventIds;
        if (!string.IsNullOrWhiteSpace(removedLabel))
        {
            seen = GitHubTwinEvents.ClearSeen(seen, GitHubTwinEvents.IssueLabeled(snapshot.Number, removedLabel));
        }

        string[] clearIds = action switch
        {
            "closed" => [GitHubTwinEvents.IssueOpened(snapshot.Number), GitHubTwinEvents.IssueReopened(snapshot.Number)],
            "reopened" => [GitHubTwinEvents.IssueClosed(snapshot.Number)],
            _ => [],
        };

        var comments = comment is not null
            ? GitHubTwinEvents.MergeComment(base.State.Comments, comment)
            : base.State.Comments;

        var merged = snapshot with
        {
            Comments = comments,
            CommentCount = Math.Max(snapshot.CommentCount, comments.Length),
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = seen,
        };

        if (string.IsNullOrWhiteSpace(eventId) || GitHubTwinEvents.HasSeen(seen, eventId))
        {
            await Store(merged).ConfigureAwait(true);
            return;
        }

        Signal? signal = action switch
        {
            "opened" or "reopened" => new GitHubIssueOpened(
                merged.Repository,
                merged.Number,
                merged.Title,
                merged.Url,
                merged.Author,
                merged.Labels,
                eventId),
            "edited" => new GitHubIssueEdited(
                merged.Repository,
                merged.Number,
                merged.Title,
                merged.Url,
                actor,
                eventId),
            "commented" when comment is not null => new GitHubIssueCommented(
                merged.Repository,
                merged.Number,
                comment.Id,
                comment.Url,
                comment.Author,
                merged.Title,
                merged.Url,
                eventId),
            "labeled" => new GitHubIssueLabeled(
                merged.Repository,
                merged.Number,
                addedLabels is { Length: > 0 } ? addedLabels : merged.Labels,
                actor,
                merged.Title,
                merged.Url,
                eventId),
            "closed" => new GitHubIssueClosed(
                merged.Repository,
                merged.Number,
                merged.Title,
                merged.Url,
                actor,
                eventId),
            _ => null,
        };

        if (signal is null)
        {
            await Store(merged).ConfigureAwait(true);
            return;
        }

        var next = merged with
        {
            SeenEventIds = GitHubTwinEvents.RecordSeen(seen, eventId, clearIds),
        };
        await Save(next, signal).ConfigureAwait(true);
    }

    private async Task<GitHubIssueState> EnsureHydratedAsync(CancellationToken ct)
    {
        if (base.State.Number > 0)
        {
            return base.State;
        }

        var (slug, number) = ParseKey();
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var fetched = await connection.ExecuteGetIssue(number, ct).ConfigureAwait(true);
        var next = fetched with
        {
            Comments = base.State.Comments,
            ObservedAt = Context.Time.GetUtcNow(),
            SeenEventIds = base.State.SeenEventIds,
        };
        await Store(next).ConfigureAwait(true);
        return next;
    }

    private (string Repository, int Number) ParseKey()
    {
        if (!GitHubIssueKey.TryParse(Id.Key, out var owner, out var repo, out var number))
        {
            throw new InvalidOperationException($"Invalid GitHub issue key '{Id.Key}'. Expected '{{owner}}/{{repo}}#{{number}}'.");
        }

        return ($"{owner}/{repo}", number);
    }

    private string CallerName() => Context.Caller?.For?.Principal ?? Context.Caller?.Actor.GetType().Name ?? "";
}
