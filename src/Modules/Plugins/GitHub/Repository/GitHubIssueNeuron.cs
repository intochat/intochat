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

    public Task<GitHubComment> Comment(string body, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        return MutateIssueAsync(
            (number, conn) => conn.Mutate(new(GitHubTwinOpKind.CommentOnIssue, Number: number, TextA: body.Trim()), ct),
            (_, current, res) =>
            {
                var comment = res.Comment!;
                var eventId = GitHubTwinEvents.IssueCommented(comment.Id);
                var next = current with
                {
                    Comments = GitHubTwinEvents.MergeComment(current.Comments, comment),
                    CommentCount = Math.Max(current.CommentCount + 1, current.Comments.Length + 1),
                    UpdatedAt = comment.CreatedAt,
                    ObservedAt = Context.Time.GetUtcNow(),
                    SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
                };
                return (next, BuildIssueSignal(next, "commented", comment.Author, eventId, comment), comment);
            },
            ct);
    }

    public Task Edit(string? title = null, string? body = null, CancellationToken ct = default)
    {
        if (title is null && body is null) { return Task.CompletedTask; }
        return MutateIssueAsync<bool>(
            (number, conn) => conn.Mutate(new(GitHubTwinOpKind.EditIssue, Number: number, TextA: title, TextB: body), ct),
            (number, current, res) =>
            {
                var updated = res.Issue!;
                var eventId = GitHubTwinEvents.IssueEdited(number, updated.Title, updated.Body);
                var next = updated with
                {
                    Comments = current.Comments,
                    ObservedAt = Context.Time.GetUtcNow(),
                    SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId),
                };
                return (next, BuildIssueSignal(next, "edited", CallerName(), eventId), true);
            },
            ct);
    }

    public Task AddLabels(string[] labels, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var normalized = labels.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length == 0) { return Task.CompletedTask; }

        return MutateIssueAsync<bool>(
            (number, conn) => conn.Mutate(new(GitHubTwinOpKind.AddIssueLabels, Number: number, Items: normalized), ct),
            (number, current, res) =>
            {
                var applied = res.Texts ?? [];
                var labelEventIds = normalized.Select(l => GitHubTwinEvents.IssueLabeled(number, l)).ToArray();
                var next = current with
                {
                    Labels = applied,
                    ObservedAt = Context.Time.GetUtcNow(),
                    SeenEventIds = GitHubTwinEvents.RecordSeenMany(current.SeenEventIds, labelEventIds),
                };
                return (next, BuildIssueSignal(next, "labeled", CallerName(), labelEventIds[0], addedLabels: applied), true);
            },
            ct);
    }

    public Task RemoveLabel(string label, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return MutateIssueAsync<bool>(
            (number, conn) => conn.Mutate(new(GitHubTwinOpKind.RemoveIssueLabel, Number: number, TextA: label.Trim()), ct),
            (number, current, res) =>
            {
                var next = current with
                {
                    Labels = res.Texts ?? [],
                    ObservedAt = Context.Time.GetUtcNow(),
                    SeenEventIds = GitHubTwinEvents.ClearSeen(current.SeenEventIds, GitHubTwinEvents.IssueLabeled(number, label)),
                };
                return (next, null, true);
            },
            ct);
    }

    public Task Assign(string[] logins, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(logins);
        var normalized = logins.Where(static l => !string.IsNullOrWhiteSpace(l)).Select(static l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (normalized.Length == 0) { return Task.CompletedTask; }

        return MutateIssueAsync<bool>(
            (number, conn) => conn.Mutate(new(GitHubTwinOpKind.AssignIssue, Number: number, Items: normalized), ct),
            (_, current, res) => (current with { Assignees = res.Texts ?? [], ObservedAt = Context.Time.GetUtcNow() }, null, true),
            ct);
    }

    public Task Close(CancellationToken ct = default) => SetOpenStateAsync(open: false, ct);

    public Task Reopen(CancellationToken ct = default) => SetOpenStateAsync(open: true, ct);

    private Task SetOpenStateAsync(bool open, CancellationToken ct) =>
        MutateIssueAsync<bool>(
            (number, conn) => conn.Mutate(new(GitHubTwinOpKind.SetIssueOpenState, Number: number, Flag: open), ct),
            (number, current, res) =>
            {
                var eventId = open ? GitHubTwinEvents.IssueReopened(number) : GitHubTwinEvents.IssueClosed(number);
                string[] clearIds = open
                    ? [GitHubTwinEvents.IssueClosed(number)]
                    : [GitHubTwinEvents.IssueOpened(number), GitHubTwinEvents.IssueReopened(number)];
                var next = res.Issue! with
                {
                    Comments = current.Comments,
                    ObservedAt = Context.Time.GetUtcNow(),
                    SeenEventIds = GitHubTwinEvents.RecordSeen(current.SeenEventIds, eventId, clearIds),
                };
                return (next, BuildIssueSignal(next, open ? "reopened" : "closed", CallerName(), eventId), true);
            },
            ct);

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

        await Save(merged, BuildIssueSignal(merged, "opened", merged.Author, eventId)!).ConfigureAwait(true);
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

        if (string.IsNullOrWhiteSpace(eventId) || GitHubTwinEvents.HasSeen(seen, eventId)
            || BuildIssueSignal(merged, action, actor, eventId, comment, addedLabels) is not { } signal)
        {
            await Store(merged).ConfigureAwait(true);
            return;
        }

        await Save(merged with { SeenEventIds = GitHubTwinEvents.RecordSeen(seen, eventId, clearIds) }, signal).ConfigureAwait(true);
    }

    private async Task<TResult> MutateIssueAsync<TResult>(
        Func<int, IGitHubInbound, Task<GitHubTwinResult>> run,
        Func<int, GitHubIssueState, GitHubTwinResult, (GitHubIssueState Next, Signal? Signal, TResult Result)> apply,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (slug, number) = ParseKey();
        var current = await EnsureHydratedAsync(ct).ConfigureAwait(true);
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var response = await run(number, connection).ConfigureAwait(true);
        var (next, signal, result) = apply(number, current, response);
        if (signal is null) { await Store(next).ConfigureAwait(true); }
        else { await Save(next, signal).ConfigureAwait(true); }
        await Brain.Get<IGitHubRepoSync>(next.Repository).UpsertIssueSummary(next.ToSummary(), ct).ConfigureAwait(true);
        return result;
    }

    private static Signal? BuildIssueSignal(
        GitHubIssueState state,
        string action,
        string actor,
        string eventId,
        GitHubComment? comment = null,
        string[]? addedLabels = null) => action switch
        {
            "opened" or "reopened" => new GitHubIssueOpened(state.Repository, state.Number, state.Title, state.Url, state.Author, state.Labels, eventId),
            "edited" => new GitHubIssueEdited(state.Repository, state.Number, state.Title, state.Url, actor, eventId),
            "commented" when comment is not null => new GitHubIssueCommented(state.Repository, state.Number, comment.Id, comment.Url, comment.Author, state.Title, state.Url, eventId),
            "labeled" => new GitHubIssueLabeled(state.Repository, state.Number, addedLabels is { Length: > 0 } ? addedLabels : state.Labels, actor, state.Title, state.Url, eventId),
            "closed" => new GitHubIssueClosed(state.Repository, state.Number, state.Title, state.Url, actor, eventId),
            _ => null,
        };

    private async Task<GitHubIssueState> EnsureHydratedAsync(CancellationToken ct)
    {
        if (base.State.Number > 0) { return base.State; }

        var (slug, number) = ParseKey();
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, slug, ct).ConfigureAwait(true);
        var fetched = (await connection.Query(new(GitHubTwinOpKind.GetIssue, Number: number), ct).ConfigureAwait(true)).Issue!;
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
