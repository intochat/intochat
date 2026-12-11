using System.Globalization;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Linear.Signals;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin neuron for a single Linear issue, keyed by issue identifier (e.g. <c>"TEAM-42"</c>).</summary>
[Neuron(LinearKeys.IssueNeuronType, State = "linear-issue")]
internal sealed class LinearIssueNeuron(ILogger<LinearIssueNeuron>? logger = null) : Neuron<LinearIssueState>, ILinearIssue, ILinearIssueSync
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearIssueNeuron>.Instance;

    public new async Task<LinearIssueState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var identifier = EffectiveIdentifier();
        if (string.IsNullOrEmpty(base.State.Id)
            && await LinearTwinSupport.QueryFirstConnectedAsync(
                Brain, Id.Brain, _logger, new(LinearTwinOpKind.ReadIssue, Key: identifier), static r => r.Issue, ct).ConfigureAwait(true) is { } remote)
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
        if (string.Equals(current.Status, targetStatus, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var remote = (await LinearTwinSupport.MutateFirstConnectedAsync(
            Brain, Id.Brain, _logger, new(LinearTwinOpKind.TransitionIssue, Key: current.Identifier, TextA: targetStatus), ct).ConfigureAwait(true))?.Issue;

        var now = Context.Time.GetUtcNow();
        var next = MergeRemote(current, remote, now) with { Status = remote?.Status is { Length: > 0 } s ? s : targetStatus };
        var dedupeKey = IssueDedupeKey("transition", next.Id, next.UpdatedAt);
        var updateKey = IssueDedupeKey("update", next.Id, next.UpdatedAt);
        next = next with
        {
            SeenEventKeys = LinearTwinSupport.RecordEventKey(
                LinearTwinSupport.RecordEventKey(next.SeenEventKeys, dedupeKey),
                updateKey),
        };

        var signal = new LinearIssueTransitioned(
            next.Id,
            next.Identifier,
            current.Status,
            next.Status,
            next.Title,
            next.Url,
            next.Assignee,
            next.Team,
            next.Project,
            next.Milestone,
            LinearTwinSupport.SubjectOf(null, next.Id),
            VersionOf(next.UpdatedAt));

        await Save(next, signal).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task UpdateSpec(string? title = null, string? description = null, string[]? addBlockedBy = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        if (title is null && description is null && (addBlockedBy is null || addBlockedBy.Length == 0))
        {
            return;
        }

        var remote = (await LinearTwinSupport.MutateFirstConnectedAsync(
            Brain, Id.Brain, _logger,
            new(LinearTwinOpKind.UpdateIssueSpec, Key: current.Identifier, TextA: title, TextB: description, Items: addBlockedBy),
            ct).ConfigureAwait(true))?.Issue;

        var merged = MergeRemote(current, remote, Context.Time.GetUtcNow());
        var next = merged with
        {
            Title = title ?? merged.Title,
            Description = description ?? merged.Description,
            BlockedBy = LinearTwinSupport.MergeUnique(merged.BlockedBy, addBlockedBy, StringComparer.OrdinalIgnoreCase),
        };
        next = next with { SeenEventKeys = LinearTwinSupport.RecordEventKey(next.SeenEventKeys, IssueDedupeKey("update", next.Id, next.UpdatedAt)) };

        await Save(next, BuildUpdatedSignal(next, organizationId: null)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task Assign(string? userOrAgent, CancellationToken ct = default)
    {
        RequireSameBrain();
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var targetAssignee = string.IsNullOrWhiteSpace(userOrAgent) ? null : userOrAgent.Trim();

        var remote = (await LinearTwinSupport.MutateFirstConnectedAsync(
            Brain, Id.Brain, _logger, new(LinearTwinOpKind.AssignIssue, Key: current.Identifier, TextA: targetAssignee), ct).ConfigureAwait(true))?.Issue;

        var next = MergeRemote(current, remote, Context.Time.GetUtcNow()) with
        {
            Assignee = remote is not null ? remote.Assignee : targetAssignee,
        };
        next = next with { SeenEventKeys = LinearTwinSupport.RecordEventKey(next.SeenEventKeys, IssueDedupeKey("update", next.Id, next.UpdatedAt)) };

        await Save(next, BuildUpdatedSignal(next, organizationId: null)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task Comment(string markdown, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(markdown);

        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var remoteComment = (await LinearTwinSupport.MutateFirstConnectedAsync(
            Brain, Id.Brain, _logger, new(LinearTwinOpKind.CreateComment, Key: current.Identifier, TextA: markdown), ct).ConfigureAwait(true))?.Comment;

        var now = Context.Time.GetUtcNow();
        var entry = remoteComment ?? new LinearCommentEntry
        {
            Id = $"cmt-{Guid.NewGuid():N}",
            Author = Context.Caller?.For?.Account ?? "app",
            Body = markdown,
            Url = current.Url,
            CreatedAt = now,
        };

        await RecordCommentAsync(current, entry, organizationId: null, emitSignal: true, fallbackUpdatedAt: now).ConfigureAwait(true);
    }

    public Task SeedFromTeam(LinearIssueState state, string dedupeKey, string? organizationId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");

        var createKey = IssueDedupeKey("create", state.Id, state.UpdatedAt);
        var alreadyCreated = LinearTwinSupport.HasSeen(base.State.SeenEventKeys, dedupeKey)
            || LinearTwinSupport.HasSeen(base.State.SeenEventKeys, createKey);

        var next = state with
        {
            Identifier = LinearKeys.NormalizeIssueKey(state.Identifier),
            SeenEventKeys = LinearTwinSupport.RecordEventKey(
                LinearTwinSupport.RecordEventKey(base.State.SeenEventKeys, dedupeKey),
                createKey),
        };

        return alreadyCreated
            ? Store(next)
            : Save(next, BuildIssueChangeSignals(next, organizationId ?? "", isNew: true, previousStatus: next.Status, hadPrior: false));
    }

    public Task ApplyWebhookEvent(LinearWebhookEvent receipt, string organizationId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");

        var now = Context.Time.GetUtcNow();
        var current = EnsureIdentity(base.State, !string.IsNullOrWhiteSpace(receipt.Identifier) ? LinearKeys.NormalizeIssueKey(receipt.Identifier!) : EffectiveIdentifier());

        if (receipt.Type == "Comment")
        {
            if (!string.Equals(receipt.Action, "create", StringComparison.OrdinalIgnoreCase)
                || receipt.CommentId is not { Length: > 0 } commentId
                || receipt.IssueId is not { Length: > 0 } commentedIssueId)
            {
                return Task.CompletedTask;
            }

            var entry = new LinearCommentEntry
            {
                Id = commentId,
                Author = receipt.CommentAuthor ?? "",
                Body = receipt.CommentBody ?? "",
                Url = receipt.Url ?? "",
                CreatedAt = receipt.CreatedAt ?? receipt.UpdatedAt ?? now,
            };
            var basis = string.IsNullOrWhiteSpace(base.State.Id) ? current with { Id = commentedIssueId } : current;
            return RecordCommentAsync(basis, entry, organizationId, emitSignal: true, subjectIssueId: commentedIssueId);
        }

        if (receipt.Type != "Issue" || receipt.IssueId is not { Length: > 0 } issueId)
        {
            return Task.CompletedTask;
        }

        var stamp = receipt.UpdatedAt ?? now;
        var eventKey = IssueDedupeKey(receipt.Action, issueId, stamp);
        if (LinearTwinSupport.HasSeen(current.SeenEventKeys, eventKey))
        {
            return Task.CompletedTask;
        }

        // If an outbound mutation already processed this exact timestamp, ignore the webhook echo.
        if (receipt.UpdatedAt is { } remoteStamp
            && (LinearTwinSupport.HasSeen(current.SeenEventKeys, IssueDedupeKey("create", issueId, remoteStamp))
                || LinearTwinSupport.HasSeen(current.SeenEventKeys, IssueDedupeKey("transition", issueId, remoteStamp))
                || LinearTwinSupport.HasSeen(current.SeenEventKeys, IssueDedupeKey("update", issueId, remoteStamp))))
        {
            return Task.CompletedTask;
        }

        if (string.Equals(receipt.Action, "remove", StringComparison.OrdinalIgnoreCase))
        {
            var removedState = current with
            {
                Id = issueId,
                Removed = true,
                UpdatedAt = stamp,
                SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, eventKey),
            };
            return Save(removedState, BuildUpdatedSignal(removedState, organizationId, removed: true));
        }

        var hadPrior = !string.IsNullOrEmpty(base.State.Id);
        var previousStatus = current.Status;
        var nextIssue = current with
        {
            Id = issueId,
            Identifier = !string.IsNullOrWhiteSpace(receipt.Identifier) ? LinearKeys.NormalizeIssueKey(receipt.Identifier!) : current.Identifier,
            Title = receipt.Title ?? current.Title,
            Description = receipt.Description ?? current.Description,
            Url = receipt.Url ?? current.Url,
            Status = !string.IsNullOrWhiteSpace(receipt.State) ? receipt.State! : current.Status,
            Priority = receipt.Priority != 0 ? receipt.Priority : current.Priority,
            Assignee = receipt.Assignee ?? current.Assignee,
            Team = !string.IsNullOrWhiteSpace(receipt.Team) ? LinearKeys.NormalizeTeamKey(receipt.Team!) : current.Team,
            Project = receipt.Project ?? current.Project,
            Milestone = receipt.Milestone ?? current.Milestone,
            Labels = receipt.Labels ?? current.Labels,
            Blocks = receipt.Blocks ?? current.Blocks,
            BlockedBy = receipt.BlockedBy ?? current.BlockedBy,
            CreatedAt = receipt.CreatedAt ?? current.CreatedAt,
            UpdatedAt = stamp,
            Removed = false,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, eventKey),
        };

        var signals = BuildIssueChangeSignals(nextIssue, organizationId, isNew: !hadPrior || string.Equals(receipt.Action, "create", StringComparison.OrdinalIgnoreCase), previousStatus, hadPrior);
        return Save(nextIssue, signals);
    }

    public Task ApplySyncedIssue(LinearIssueState snapshot, string organizationId, bool isNew, bool emitSignal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");

        var existingKnown = !string.IsNullOrEmpty(base.State.Id);
        var dedupeKey = IssueDedupeKey(isNew ? "create" : "update", snapshot.Id, snapshot.UpdatedAt);
        if ((existingKnown && base.State.UpdatedAt >= snapshot.UpdatedAt)
            || LinearTwinSupport.HasSeen(base.State.SeenEventKeys, dedupeKey))
        {
            return Task.CompletedTask;
        }

        var previousStatus = base.State.Status;
        var next = snapshot with
        {
            Identifier = LinearKeys.NormalizeIssueKey(snapshot.Identifier),
            Comments = snapshot.Comments.Length > 0 ? snapshot.Comments : base.State.Comments,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(base.State.SeenEventKeys, dedupeKey),
        };

        return emitSignal
            ? Save(next, BuildIssueChangeSignals(next, organizationId, isNew, previousStatus, existingKnown))
            : Store(next);
    }

    public Task ApplySyncedComment(LinearCommentEntry comment, string organizationId, bool emitSignal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "issue");
        return RecordCommentAsync(EnsureIdentity(base.State, EffectiveIdentifier()), comment, organizationId, emitSignal);
    }

    private Task RecordCommentAsync(
        LinearIssueState current,
        LinearCommentEntry comment,
        string? organizationId,
        bool emitSignal,
        string? subjectIssueId = null,
        DateTimeOffset? fallbackUpdatedAt = null)
    {
        var commentKey = CommentDedupeKey(comment.Id);
        if (LinearTwinSupport.HasSeen(current.SeenEventKeys, commentKey))
        {
            return Task.CompletedTask;
        }

        var next = current with
        {
            Comments = UpsertComment(current.Comments, comment),
            UpdatedAt = fallbackUpdatedAt is { } now ? (comment.CreatedAt > current.UpdatedAt ? comment.CreatedAt : now) : current.UpdatedAt,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, commentKey),
        };

        if (!emitSignal)
        {
            return Store(next);
        }

        var issueId = subjectIssueId ?? next.Id;
        return Save(next, new LinearCommentAdded(
            comment.Id,
            issueId,
            next.Identifier,
            comment.Author,
            LinearTwinSupport.SubjectOf(organizationId, issueId),
            comment.Url));
    }

    private Signal[] BuildIssueChangeSignals(LinearIssueState next, string organizationId, bool isNew, string previousStatus, bool hadPrior)
    {
        var subject = LinearTwinSupport.SubjectOf(organizationId, next.Id);
        var version = VersionOf(next.UpdatedAt);

        if (isNew)
        {
            return
            [
                new LinearIssueCreated(
                    next.Id, next.Identifier, next.Title, next.Url, next.Status, next.Priority,
                    next.Assignee, next.Team, next.Project, next.Milestone,
                    next.Labels, next.Blocks, next.BlockedBy, subject, version),
            ];
        }

        if (hadPrior && !string.Equals(previousStatus, next.Status, StringComparison.OrdinalIgnoreCase))
        {
            return
            [
                new LinearIssueTransitioned(
                    next.Id, next.Identifier, previousStatus, next.Status, next.Title, next.Url,
                    next.Assignee, next.Team, next.Project, next.Milestone, subject, version),
            ];
        }

        return [BuildUpdatedSignal(next, organizationId)];
    }

    private static LinearIssueUpdated BuildUpdatedSignal(LinearIssueState next, string? organizationId, bool removed = false)
        => new(
            next.Id, next.Identifier, next.Title, next.Url, next.Status, next.Priority,
            next.Assignee, next.Team, next.Project, next.Milestone,
            next.Labels, next.Blocks, next.BlockedBy, removed,
            LinearTwinSupport.SubjectOf(organizationId, next.Id),
            VersionOf(next.UpdatedAt));

    private async Task NotifyAggregatesAsync(LinearIssueState next, CancellationToken ct)
    {
        var summary = next.ToSummary();
        var teamKey = !string.IsNullOrWhiteSpace(next.Team)
            ? LinearKeys.NormalizeTeamKey(next.Team!)
            : LinearKeys.TeamKeyFromIdentifier(next.Identifier);

        await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, teamKey))
            .RecordIssueSummary(summary, ct: ct)
            .ConfigureAwait(true);

        if (!string.IsNullOrWhiteSpace(next.Project))
        {
            await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, next.Project!))
                .UpsertIssue(summary, ct)
                .ConfigureAwait(true);
        }
    }

    private string EffectiveIdentifier() => LinearKeys.NormalizeIssueKey(string.IsNullOrWhiteSpace(base.State.Identifier) ? Id.Key : base.State.Identifier);

    private static LinearIssueState EnsureIdentity(LinearIssueState state, string identifier)
    {
        var id = string.IsNullOrWhiteSpace(state.Id) ? identifier : state.Id;
        var team = string.IsNullOrWhiteSpace(state.Team) ? LinearKeys.TeamKeyFromIdentifier(identifier) : state.Team;
        return string.Equals(state.Id, id, StringComparison.Ordinal)
            && string.Equals(state.Identifier, identifier, StringComparison.Ordinal)
            && string.Equals(state.Team, team, StringComparison.Ordinal)
            ? state
            : state with { Id = id, Identifier = identifier, Team = team };
    }

    private static LinearIssueState MergeRemote(LinearIssueState current, LinearIssueState? remote, DateTimeOffset now) =>
        remote is null
            ? current with { UpdatedAt = now }
            : current with
            {
                Id = string.IsNullOrWhiteSpace(remote.Id) ? current.Id : remote.Id,
                Identifier = string.IsNullOrWhiteSpace(remote.Identifier) ? current.Identifier : LinearKeys.NormalizeIssueKey(remote.Identifier),
                Title = string.IsNullOrWhiteSpace(remote.Title) ? current.Title : remote.Title,
                Description = string.IsNullOrEmpty(remote.Description) ? current.Description : remote.Description,
                Url = string.IsNullOrWhiteSpace(remote.Url) ? current.Url : remote.Url,
                Status = string.IsNullOrWhiteSpace(remote.Status) ? current.Status : remote.Status,
                Priority = remote.Priority != 0 ? remote.Priority : current.Priority,
                Assignee = remote.Assignee ?? current.Assignee,
                Team = remote.Team ?? current.Team,
                Project = remote.Project ?? current.Project,
                Milestone = remote.Milestone ?? current.Milestone,
                ParentId = remote.ParentId ?? current.ParentId,
                Labels = remote.Labels.Length > 0 ? remote.Labels : current.Labels,
                Blocks = remote.Blocks.Length > 0 ? remote.Blocks : current.Blocks,
                BlockedBy = remote.BlockedBy.Length > 0 ? remote.BlockedBy : current.BlockedBy,
                CreatedAt = remote.CreatedAt ?? current.CreatedAt,
                UpdatedAt = remote.UpdatedAt > DateTimeOffset.MinValue ? remote.UpdatedAt : now,
            };

    private static LinearCommentEntry[] UpsertComment(LinearCommentEntry[] existing, LinearCommentEntry entry)
        => [.. existing.Where(c => !string.Equals(c.Id, entry.Id, StringComparison.Ordinal)).Append(entry).OrderBy(static c => c.CreatedAt)];

    private static string IssueDedupeKey(string action, string issueId, DateTimeOffset updatedAt)
        => $"issue:{action.ToLowerInvariant()}:{issueId}:{updatedAt.ToUnixTimeMilliseconds()}";

    private static string CommentDedupeKey(string commentId) => $"comment:{commentId}";

    private static string VersionOf(DateTimeOffset updatedAt)
        => updatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
}
