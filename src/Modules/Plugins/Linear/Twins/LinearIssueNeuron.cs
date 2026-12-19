using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Linear.Signals;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear;

[Neuron(LinearKeys.IssueNeuronType, State = "linear-issue")]
internal sealed class LinearIssueNeuron(ILogger<LinearIssueNeuron>? logger = null) : Neuron<LinearIssueState>, ILinearIssue, ILinearIssueSync
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearIssueNeuron>.Instance;

    public new async Task<LinearIssueState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var identifier = EffectiveIdentifier();
        if (string.IsNullOrEmpty(base.State.Id)
            && await LinearTwinSupport.QueryFirstConnectedAsync(Brain, Id.Brain, _logger, new(LinearTwinOpKind.ReadIssue, Key: identifier), static r => r.Issue, ct).ConfigureAwait(true) is { } remote)
        {
            return remote with { Identifier = identifier };
        }
        return EnsureIdentity(base.State, identifier);
    }

    public async Task Transition(string statusName, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(statusName);
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var targetStatus = statusName.Trim();
        if (string.Equals(current.Status, targetStatus, StringComparison.OrdinalIgnoreCase)) { return; }
        var remote = (await LinearTwinSupport.MutateFirstConnectedAsync(Brain, Id.Brain, _logger, new(LinearTwinOpKind.TransitionIssue, Key: current.Identifier, TextA: targetStatus), ct).ConfigureAwait(true))?.Issue;
        var next = LinearIssueSignalMapper.MergeRemote(current, remote, Context.Time.GetUtcNow()) with { Status = remote?.Status is { Length: > 0 } s ? s : targetStatus };
        next = next with
        {
            SeenEventKeys = LinearTwinSupport.RecordEventKey(
                LinearTwinSupport.RecordEventKey(next.SeenEventKeys, LinearIssueSignalMapper.IssueDedupeKey("transition", next.Id, next.UpdatedAt)),
                LinearIssueSignalMapper.IssueDedupeKey("update", next.Id, next.UpdatedAt)),
        };
        await Save(next, LinearIssueSignalMapper.BuildTransitionSignal(current.Status, next)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task UpdateSpec(string? title = null, string? description = null, string[]? addBlockedBy = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        if (title is null && description is null && addBlockedBy is not { Length: > 0 }) { return; }
        var remote = (await LinearTwinSupport.MutateFirstConnectedAsync(Brain, Id.Brain, _logger, new(LinearTwinOpKind.UpdateIssueSpec, Key: current.Identifier, TextA: title, TextB: description, Items: addBlockedBy), ct).ConfigureAwait(true))?.Issue;
        var merged = LinearIssueSignalMapper.MergeRemote(current, remote, Context.Time.GetUtcNow());
        var next = merged with { Title = title ?? merged.Title, Description = description ?? merged.Description, BlockedBy = LinearTwinSupport.MergeUnique(merged.BlockedBy, addBlockedBy, StringComparer.OrdinalIgnoreCase) };
        next = next with { SeenEventKeys = LinearTwinSupport.RecordEventKey(next.SeenEventKeys, LinearIssueSignalMapper.IssueDedupeKey("update", next.Id, next.UpdatedAt)) };
        await Save(next, LinearIssueSignalMapper.BuildUpdatedSignal(next, organizationId: null)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task Assign(string? userOrAgent, CancellationToken ct = default)
    {
        RequireSameBrain();
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var targetAssignee = string.IsNullOrWhiteSpace(userOrAgent) ? null : userOrAgent.Trim();
        var remote = (await LinearTwinSupport.MutateFirstConnectedAsync(Brain, Id.Brain, _logger, new(LinearTwinOpKind.AssignIssue, Key: current.Identifier, TextA: targetAssignee), ct).ConfigureAwait(true))?.Issue;
        var next = LinearIssueSignalMapper.MergeRemote(current, remote, Context.Time.GetUtcNow()) with { Assignee = remote is not null ? remote.Assignee : targetAssignee };
        next = next with { SeenEventKeys = LinearTwinSupport.RecordEventKey(next.SeenEventKeys, LinearIssueSignalMapper.IssueDedupeKey("update", next.Id, next.UpdatedAt)) };
        await Save(next, LinearIssueSignalMapper.BuildUpdatedSignal(next, organizationId: null)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task Comment(string markdown, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(markdown);
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var remoteComment = (await LinearTwinSupport.MutateFirstConnectedAsync(Brain, Id.Brain, _logger, new(LinearTwinOpKind.CreateComment, Key: current.Identifier, TextA: markdown), ct).ConfigureAwait(true))?.Comment;
        var now = Context.Time.GetUtcNow();
        var entry = remoteComment ?? new LinearCommentEntry { Id = $"cmt-{Guid.NewGuid():N}", Author = Context.Caller?.For?.Account ?? "app", Body = markdown, Url = current.Url, CreatedAt = now };
        await RecordCommentAsync(current, entry, organizationId: null, emitSignal: true, fallbackUpdatedAt: now).ConfigureAwait(true);
    }

    public Task SeedFromTeam(LinearIssueState state, string dedupeKey, string? organizationId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");
        var createKey = LinearIssueSignalMapper.IssueDedupeKey("create", state.Id, state.UpdatedAt);
        var alreadyCreated = LinearTwinSupport.HasSeen(base.State.SeenEventKeys, dedupeKey) || LinearTwinSupport.HasSeen(base.State.SeenEventKeys, createKey);
        var next = state with { Identifier = LinearKeys.NormalizeIssueKey(state.Identifier), SeenEventKeys = LinearTwinSupport.RecordEventKey(LinearTwinSupport.RecordEventKey(base.State.SeenEventKeys, dedupeKey), createKey) };
        return alreadyCreated ? Store(next) : Save(next, LinearIssueSignalMapper.BuildIssueChangeSignals(next, organizationId ?? "", isNew: true, previousStatus: next.Status, hadPrior: false));
    }

    public Task ApplyWebhookEvent(LinearWebhookEvent receipt, string organizationId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");
        var now = Context.Time.GetUtcNow();
        var current = EnsureIdentity(base.State, !string.IsNullOrWhiteSpace(receipt.Identifier) ? LinearKeys.NormalizeIssueKey(receipt.Identifier!) : EffectiveIdentifier());
        if (receipt.Type == "Comment") { return ApplyWebhookComment(current, receipt, organizationId, now); }
        return receipt.Type == "Issue" && receipt.IssueId is { Length: > 0 } issueId ? ApplyWebhookIssue(current, receipt, issueId, organizationId, now) : Task.CompletedTask;
    }

    public Task ApplySyncedIssue(LinearIssueState snapshot, string organizationId, bool isNew, bool emitSignal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");
        var existingKnown = !string.IsNullOrEmpty(base.State.Id);
        var dedupeKey = LinearIssueSignalMapper.IssueDedupeKey(isNew ? "create" : "update", snapshot.Id, snapshot.UpdatedAt);
        if ((existingKnown && base.State.UpdatedAt >= snapshot.UpdatedAt) || LinearTwinSupport.HasSeen(base.State.SeenEventKeys, dedupeKey)) { return Task.CompletedTask; }
        var previousStatus = base.State.Status;
        var next = snapshot with { Identifier = LinearKeys.NormalizeIssueKey(snapshot.Identifier), Comments = snapshot.Comments.Length > 0 ? snapshot.Comments : base.State.Comments, SeenEventKeys = LinearTwinSupport.RecordEventKey(base.State.SeenEventKeys, dedupeKey) };
        return emitSignal ? Save(next, LinearIssueSignalMapper.BuildIssueChangeSignals(next, organizationId, isNew, previousStatus, existingKnown)) : Store(next);
    }

    public Task ApplySyncedComment(LinearCommentEntry comment, string organizationId, bool emitSignal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");
        return RecordCommentAsync(EnsureIdentity(base.State, EffectiveIdentifier()), comment, organizationId, emitSignal);
    }

    private Task ApplyWebhookComment(LinearIssueState current, LinearWebhookEvent receipt, string organizationId, DateTimeOffset now)
    {
        if (!string.Equals(receipt.Action, "create", StringComparison.OrdinalIgnoreCase) || receipt.CommentId is not { Length: > 0 } commentId || receipt.IssueId is not { Length: > 0 } commentedIssueId)
        { return Task.CompletedTask; }
        var entry = new LinearCommentEntry { Id = commentId, Author = receipt.CommentAuthor ?? "", Body = receipt.CommentBody ?? "", Url = receipt.Url ?? "", CreatedAt = receipt.CreatedAt ?? receipt.UpdatedAt ?? now };
        var basis = string.IsNullOrWhiteSpace(base.State.Id) ? current with { Id = commentedIssueId } : current;
        return RecordCommentAsync(basis, entry, organizationId, emitSignal: true, subjectIssueId: commentedIssueId);
    }

    private Task ApplyWebhookIssue(LinearIssueState current, LinearWebhookEvent receipt, string issueId, string organizationId, DateTimeOffset now)
    {
        var stamp = receipt.UpdatedAt ?? now;
        var eventKey = LinearIssueSignalMapper.IssueDedupeKey(receipt.Action, issueId, stamp);
        if (LinearTwinSupport.HasSeen(current.SeenEventKeys, eventKey) || LinearIssueSignalMapper.HasProcessedOutboundEcho(current.SeenEventKeys, issueId, receipt.UpdatedAt))
        { return Task.CompletedTask; }
        if (string.Equals(receipt.Action, "remove", StringComparison.OrdinalIgnoreCase))
        {
            var removed = current with { Id = issueId, Removed = true, UpdatedAt = stamp, SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, eventKey) };
            return Save(removed, LinearIssueSignalMapper.BuildUpdatedSignal(removed, organizationId, removed: true));
        }
        var hadPrior = !string.IsNullOrEmpty(base.State.Id);
        var nextIssue = LinearIssueSignalMapper.ApplyWebhookFields(current, receipt, issueId, stamp, eventKey);
        return Save(nextIssue, LinearIssueSignalMapper.BuildIssueChangeSignals(nextIssue, organizationId, isNew: !hadPrior || string.Equals(receipt.Action, "create", StringComparison.OrdinalIgnoreCase), current.Status, hadPrior));
    }

    private Task RecordCommentAsync(LinearIssueState current, LinearCommentEntry comment, string? organizationId, bool emitSignal, string? subjectIssueId = null, DateTimeOffset? fallbackUpdatedAt = null)
    {
        var commentKey = LinearIssueSignalMapper.CommentDedupeKey(comment.Id);
        if (LinearTwinSupport.HasSeen(current.SeenEventKeys, commentKey)) { return Task.CompletedTask; }
        var next = current with
        {
            Comments = [.. current.Comments.Where(c => !string.Equals(c.Id, comment.Id, StringComparison.Ordinal)).Append(comment).OrderBy(static c => c.CreatedAt)],
            UpdatedAt = fallbackUpdatedAt is { } now ? (comment.CreatedAt > current.UpdatedAt ? comment.CreatedAt : now) : current.UpdatedAt,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, commentKey),
        };
        if (!emitSignal) { return Store(next); }
        var issueId = subjectIssueId ?? next.Id;
        return Save(next, new LinearCommentAdded(comment.Id, issueId, next.Identifier, comment.Author, LinearTwinSupport.SubjectOf(organizationId, issueId), comment.Url));
    }

    private async Task NotifyAggregatesAsync(LinearIssueState next, CancellationToken ct)
    {
        var summary = next.ToSummary();
        var teamKey = !string.IsNullOrWhiteSpace(next.Team) ? LinearKeys.NormalizeTeamKey(next.Team!) : LinearKeys.TeamKeyFromIdentifier(next.Identifier);
        await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, teamKey)).RecordIssueSummary(summary, ct: ct).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(next.Project)) { await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, next.Project!)).UpsertIssue(summary, ct).ConfigureAwait(true); }
    }

    private string EffectiveIdentifier() => LinearKeys.NormalizeIssueKey(string.IsNullOrWhiteSpace(base.State.Identifier) ? Id.Key : base.State.Identifier);

    private static LinearIssueState EnsureIdentity(LinearIssueState state, string identifier)
    {
        var id = string.IsNullOrWhiteSpace(state.Id) ? identifier : state.Id;
        var team = string.IsNullOrWhiteSpace(state.Team) ? LinearKeys.TeamKeyFromIdentifier(identifier) : state.Team;
        return string.Equals(state.Id, id, StringComparison.Ordinal) && string.Equals(state.Identifier, identifier, StringComparison.Ordinal) && string.Equals(state.Team, team, StringComparison.Ordinal)
            ? state : state with { Id = id, Identifier = identifier, Team = team };
    }
}
