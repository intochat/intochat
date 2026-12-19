using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.SkillVerifier;

internal sealed class ScenarioIsolatedServiceProvider(IServiceProvider? inner) : IServiceProvider
{
    private readonly ScenarioTwinState _state = new();

    public object? GetService(Type serviceType)
        => serviceType == typeof(ScenarioTwinState) ? _state : inner?.GetService(serviceType);
}

internal sealed class ScenarioTwinState
{
    public ConcurrentDictionary<string, GitHubPrState> PullRequests { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, string> Diffs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, GitHubInlineComment[]> InlineComments { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ConnectedMailboxes { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _draftCounts = new(StringComparer.OrdinalIgnoreCase);
    private long _nextId = 100;

    public long NextId() => Interlocked.Increment(ref _nextId);
    public int IncrementDraftCount(string mailbox) => _draftCounts.AddOrUpdate(mailbox, 1, static (_, c) => c + 1);
    public int GetDraftCount(string mailbox) => _draftCounts.GetValueOrDefault(mailbox, 0);
}

internal sealed partial class ScenarioGitHubRepoTwinNeuron : Neuron, IGitHubRepo
{
    public Task<GitHubRepoState> State(CancellationToken ct = default)
    {
        var parts = Id.Key.Split('/', 2);
        return Task.FromResult(new GitHubRepoState
        {
            RepositoryId = 1001,
            Owner = parts.Length > 0 ? parts[0] : "intochat",
            Name = parts.Length > 1 ? parts[1] : "intochat",
            DefaultBranch = "main",
            Connected = true,
        });
    }

    public Task<GitHubIssueSummary[]> OpenIssues(string? label = null, string? assignee = null, CancellationToken ct = default)
        => Task.FromResult<GitHubIssueSummary[]>([]);
    public Task<GitHubPrSummary[]> OpenPullRequests(string? baseBranch = null, CancellationToken ct = default)
        => Task.FromResult<GitHubPrSummary[]>([]);
    public Task<GitHubIssueSummary> CreateIssue(string title, string body = "", string[]? labels = null, string[]? assignees = null, CancellationToken ct = default)
        => throw new NotSupportedException();
    public Task<GitHubPrSummary> CreatePullRequest(string title, string head, string baseBranch = "main", string body = "", bool draft = false, CancellationToken ct = default)
        => throw new NotSupportedException();
    public Task PushBranch(string branch, string expectedCommitSha, CancellationToken ct = default) => Task.CompletedTask;
}

internal sealed partial class ScenarioGitHubPrTwinNeuron(ScenarioTwinState state) : Neuron, IGitHubPullRequest
{
    protected override Task OnActivate(CancellationToken cancellationToken)
        => Context.Wires.EnsureBrainWide(typeof(CreatorTwinScenarioBindings.ScenarioTriggerPrOpened));

    [On]
    public async Task OnScenarioTrigger(CreatorTwinScenarioBindings.ScenarioTriggerPrOpened trigger)
    {
        if (!string.Equals(trigger.PrKey, Id.Key, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!state.PullRequests.TryGetValue(Id.Key, out var pr))
        {
            throw new InvalidOperationException($"Scenario PR '{Id.Key}' is not seeded.");
        }

        await Publish(new GitHubPrOpened(pr.Repository, pr.Number, pr.Title, pr.Url, pr.HeadSha, pr.BaseBranch, pr.Author, pr.IsDraft, trigger.EventId)).ConfigureAwait(true);
    }

    public Task<GitHubPrState> State(CancellationToken ct = default)
        => Task.FromResult(state.PullRequests.TryGetValue(Id.Key, out var pr) ? pr : new GitHubPrState { Repository = Id.Key });

    public Task<string> Diff(CancellationToken ct = default)
        => Task.FromResult(state.Diffs.GetValueOrDefault(Id.Key, string.Empty));

    public Task<GitHubComment> Comment(string body, CancellationToken ct = default)
    {
        var comment = new GitHubComment(state.NextId(), "ino", body, body, string.Empty, Context.Time.GetUtcNow());
        if (state.PullRequests.TryGetValue(Id.Key, out var pr))
        {
            state.PullRequests[Id.Key] = pr with { Comments = [.. pr.Comments, comment] };
        }

        return Task.FromResult(comment);
    }

    public Task ReplyToReviewComment(long commentId, string body, CancellationToken ct = default) => Task.CompletedTask;

    public async Task<GitHubReview> SubmitReview(
        GitHubReviewVerdict verdict,
        string body,
        GitHubInlineComment[]? comments = null,
        CancellationToken ct = default)
    {
        var inlines = comments ?? [];
        state.InlineComments[Id.Key] = inlines;
        var reviewId = state.NextId();
        var combinedBody = inlines.Length == 0 ? body : $"{body}\n" + string.Join('\n', inlines.Select(static c => $"{c.Path}:{c.Line} {c.Body}"));
        var pr = state.PullRequests.GetValueOrDefault(Id.Key) ?? new GitHubPrState { Repository = "intochat/intochat", Number = 1, HeadSha = "head" };
        var review = new GitHubReview(reviewId, "ino-reviewer", verdict, combinedBody, combinedBody, pr.HeadSha, Context.Time.GetUtcNow(), $"{pr.Url}#pullrequestreview-{reviewId}");
        state.PullRequests[Id.Key] = pr with { Reviews = [.. pr.Reviews, review] };
        await Publish(new GitHubPrReviewed(pr.Repository, pr.Number, reviewId, verdict, "ino-reviewer", pr.HeadSha, pr.Title, pr.Url, $"rev-{reviewId}")).ConfigureAwait(true);
        return review;
    }

    public Task MarkReadyForReview(CancellationToken ct = default) => Task.CompletedTask;
    public Task Merge(GitHubMergeMethod method = GitHubMergeMethod.Squash, string? expectedHeadSha = null, CancellationToken ct = default) => Task.CompletedTask;
    public Task Close(CancellationToken ct = default) => Task.CompletedTask;
}

internal sealed partial class ScenarioGmailTwinNeuron(ScenarioTwinState state) : Neuron, IGmail
{
    protected override Task OnActivate(CancellationToken cancellationToken)
        => Context.Wires.EnsureBrainWide(typeof(CreatorTwinScenarioBindings.ScenarioTriggerGmailWakeup));

    [On]
    public async Task OnScenarioTrigger(CreatorTwinScenarioBindings.ScenarioTriggerGmailWakeup trigger)
    {
        if (string.Equals(trigger.Mailbox, Id.Key, StringComparison.OrdinalIgnoreCase))
        {
            await Publish(new MailReceived(Id.Key, trigger.HistoryId)).ConfigureAwait(true);
        }
    }

    public Task<ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new ToolSet("Gmail", []));
    public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default) => Task.FromResult(new ToolResult(false, "{}", []));

    public Task<GmailInboxResult> ReadInbox(GmailInboxRequest request, CancellationToken ct = default)
    {
        var summary = new GmailMessageSummary("msg-1", "thr-1", "customer@example.com", "Billing question", Context.Time.GetUtcNow(), "Can you check my invoice?", true);
        return Task.FromResult(GmailInboxResult.FromValue(new GmailInboxPage([summary], null, [])));
    }

    public Task<GmailMessageResult> ReadMessage(GmailMessageRequest request, CancellationToken ct = default)
    {
        var summary = new GmailMessageSummary(request.MessageId, "thr-1", "customer@example.com", "Billing question", Context.Time.GetUtcNow(), "Can you check my invoice?", true);
        return Task.FromResult(GmailMessageResult.FromValue(new GmailMessage(summary, [Id.Key], [], "Can you check my invoice?", null, false, [], false)));
    }

    public Task<GmailDraftPreviewResult> PreviewDraft(GmailDraftRequest request, CancellationToken ct = default)
    {
        var prepared = new GmailPreparedDraft(Guid.NewGuid().ToString("N"), [.. request.To], [.. request.Cc], [.. request.Bcc], request.Subject, request.Body, Context.Time.GetUtcNow().AddMinutes(10));
        return Task.FromResult(GmailDraftPreviewResult.FromValue(prepared));
    }

    public Task<GmailDraftCreationResult> CreateDraft(GmailCreateDraftRequest request, CancellationToken ct = default)
    {
        var count = state.IncrementDraftCount(Id.Key);
        var now = Context.Time.GetUtcNow();
        var op = new GmailDraftOperation(request.RequestId, request.PreviewId, Id.Key, GmailDraftOperationStatus.Completed, $"draft-{count}", null, now, now, now.AddDays(1), new GmailDraftAccounting("trace-1", "inv-1", GmailAccountingStatus.Settled));
        return Task.FromResult(GmailDraftCreationResult.FromValue(op));
    }

    public Task<GmailDraftOperationResult> GetDraftOperation(GmailDraftOperationRequest request, CancellationToken ct = default)
        => throw new NotSupportedException();
}
