using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[Neuron("github.repo", State = "github-repo")]
internal sealed class GitHubRepoNeuron : Neuron<GitHubRepoState>, IGitHubRepo, IGitHubRepoSync
{
    public new async Task<GitHubRepoState> State(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (base.State.RepositoryId > 0 && base.State.Connected)
        {
            return base.State;
        }

        var resolved = await GitHubTwinSupport.TryResolveConnectionAsync(Brain, Id.Key, ct).ConfigureAwait(true);
        if (resolved is null)
        {
            return base.State;
        }

        var (connection, coords) = resolved.Value;
        var defaultBranch = string.IsNullOrWhiteSpace(base.State.DefaultBranch) || base.State.DefaultBranch == "main"
            ? (await connection.Query(new(GitHubTwinOpKind.GetDefaultBranch), ct).ConfigureAwait(true)).Text ?? "main"
            : base.State.DefaultBranch;

        var next = WithCoords(coords) with { DefaultBranch = defaultBranch };
        await Store(next).ConfigureAwait(true);
        return next;
    }

    public async Task<GitHubIssueSummary[]> OpenIssues(string? label = null, string? assignee = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (connection, coords) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, Id.Key, ct).ConfigureAwait(true);
        var issues = (await connection.Query(new(GitHubTwinOpKind.ListOpenIssues, TextA: label, TextB: assignee), ct).ConfigureAwait(true)).IssueSummaries ?? [];

        if (string.IsNullOrWhiteSpace(label) && string.IsNullOrWhiteSpace(assignee))
        {
            await Store(WithCoords(coords) with { OpenIssues = issues, LastSyncedAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
        }

        return issues;
    }

    public async Task<GitHubPrSummary[]> OpenPullRequests(string? baseBranch = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (connection, coords) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, Id.Key, ct).ConfigureAwait(true);
        var prs = (await connection.Query(new(GitHubTwinOpKind.ListOpenPullRequests, TextA: baseBranch), ct).ConfigureAwait(true)).PrSummaries ?? [];

        if (string.IsNullOrWhiteSpace(baseBranch))
        {
            await Store(WithCoords(coords) with { OpenPullRequests = prs, LastSyncedAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
        }

        return prs;
    }

    public async Task<GitHubIssueSummary> CreateIssue(
        string title,
        string body = "",
        string[]? labels = null,
        string[]? assignees = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();
        var (connection, coords) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, Id.Key, ct).ConfigureAwait(true);
        var created = (await connection.Mutate(new(GitHubTwinOpKind.CreateIssue, TextA: title, TextB: body, Items: labels, SecondaryItems: assignees), ct).ConfigureAwait(true)).Issue!;
        var eventId = GitHubTwinEvents.IssueOpened(created.Number);

        await Brain.Get<IGitHubIssueSync>(GitHubIssueKey.Of(created.Repository, created.Number))
            .ApplyOutboundCreated(created, eventId, ct)
            .ConfigureAwait(true);

        var summary = created.ToSummary();
        await Store(WithCoords(coords) with
        {
            OpenIssues = UpsertSummary(base.State.OpenIssues, summary, static s => s.Number, summary.IsOpen),
            SeenEventIds = GitHubTwinEvents.RecordSeen(base.State.SeenEventIds, eventId),
        }).ConfigureAwait(true);
        return summary;
    }

    public async Task<GitHubPrSummary> CreatePullRequest(
        string title,
        string head,
        string baseBranch = "main",
        string body = "",
        bool draft = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(head);
        ct.ThrowIfCancellationRequested();
        var (connection, coords) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, Id.Key, ct).ConfigureAwait(true);
        var created = (await connection.Mutate(new(GitHubTwinOpKind.CreatePullRequest, TextA: title, TextB: head, TextC: baseBranch, Flag: draft, TextD: body), ct).ConfigureAwait(true)).PullRequest!;
        var eventId = GitHubTwinEvents.PrOpened(created.Number);

        await Brain.Get<IGitHubPullRequestSync>(GitHubPullRequestKey.Of(created.Repository, created.Number))
            .ApplyOutboundCreated(created, eventId, ct)
            .ConfigureAwait(true);

        var summary = created.ToSummary();
        await Store(WithCoords(coords) with
        {
            OpenPullRequests = UpsertSummary(base.State.OpenPullRequests, summary, static s => s.Number, summary.IsOpen),
            SeenEventIds = GitHubTwinEvents.RecordSeen(base.State.SeenEventIds, eventId),
        }).ConfigureAwait(true);
        return summary;
    }

    public async Task PushBranch(string branch, string expectedCommitSha, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCommitSha);
        ct.ThrowIfCancellationRequested();
        var (connection, _) = await GitHubTwinSupport.ResolveConnectionAsync(Brain, Id.Key, ct).ConfigureAwait(true);
        await connection.Mutate(new(GitHubTwinOpKind.PushBranch, TextA: branch, TextB: expectedCommitSha), ct).ConfigureAwait(true);
    }

    public Task SyncMetadata(GitHubRepoState metadata, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return Store(base.State with
        {
            RepositoryId = metadata.RepositoryId,
            Owner = metadata.Owner,
            Name = metadata.Name,
            DefaultBranch = string.IsNullOrWhiteSpace(metadata.DefaultBranch) ? base.State.DefaultBranch : metadata.DefaultBranch,
            Connected = metadata.Connected,
            ConnectionKey = metadata.ConnectionKey,
        });
    }

    public Task UpsertIssueSummary(GitHubIssueSummary summary, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return Store(base.State with
        {
            OpenIssues = UpsertSummary(base.State.OpenIssues, summary, static s => s.Number, summary.IsOpen),
        });
    }

    public Task UpsertPrSummary(GitHubPrSummary summary, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return Store(base.State with
        {
            OpenPullRequests = UpsertSummary(base.State.OpenPullRequests, summary, static s => s.Number, summary.IsOpen),
        });
    }

    public Task ReconcileSummaries(GitHubIssueSummary[] issues, GitHubPrSummary[] pullRequests, DateTimeOffset? lastWebhookAt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(pullRequests);
        return Store(base.State with
        {
            OpenIssues = issues,
            OpenPullRequests = pullRequests,
            LastSyncedAt = Context.Time.GetUtcNow(),
            LastWebhookAt = lastWebhookAt ?? base.State.LastWebhookAt,
        });
    }

    private GitHubRepoState WithCoords(GitHubRepository coords) => base.State with
    {
        RepositoryId = coords.RepositoryId,
        Owner = coords.Owner,
        Name = coords.Name,
        Connected = true,
        ConnectionKey = coords.Key,
    };

    private static T[] UpsertSummary<T>(T[] existing, T item, Func<T, int> keyOf, bool keepOpen)
    {
        var number = keyOf(item);
        var list = existing.Where(x => keyOf(x) != number).ToList();
        if (keepOpen)
        {
            list.Add(item);
        }

        return [.. list.OrderBy(keyOf)];
    }
}
