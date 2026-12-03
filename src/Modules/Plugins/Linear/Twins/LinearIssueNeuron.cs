using System.Globalization;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Linear.Signals;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin neuron for a single Linear issue, keyed by issue identifier (e.g. <c>"TEAM-42"</c>).</summary>
[Neuron(LinearKeys.IssueNeuronType, State = "linear-issue")]
internal sealed class LinearIssueNeuron : Neuron<LinearIssueState>, ILinearIssue, ILinearIssueSync
{
    public new async Task<LinearIssueState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var identifier = EffectiveIdentifier();
        if (string.IsNullOrEmpty(base.State.Id))
        {
            if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
            {
                try
                {
                    if (await Brain.Get<ILinearInbound>(connId).ReadIssue(identifier, ct).ConfigureAwait(true) is { } remote)
                    {
                        return remote with { Identifier = identifier };
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    GetLogger().LogDebug(error, "Reading remote Linear issue {Identifier} fell back to local state.", identifier);
                }
            }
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

        LinearIssueState? remote = null;
        if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
        {
            remote = await Brain.Get<ILinearInbound>(connId)
                .TransitionIssue(current.Identifier, targetStatus, ct)
                .ConfigureAwait(true);
        }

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

        LinearIssueState? remote = null;
        if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
        {
            remote = await Brain.Get<ILinearInbound>(connId)
                .UpdateIssueSpec(current.Identifier, title, description, addBlockedBy, ct)
                .ConfigureAwait(true);
        }

        var now = Context.Time.GetUtcNow();
        var merged = MergeRemote(current, remote, now);
        var nextTitle = title ?? merged.Title;
        var nextDescription = description ?? merged.Description;
        var nextBlockedBy = LinearTwinSupport.MergeUnique(merged.BlockedBy, addBlockedBy, StringComparer.OrdinalIgnoreCase);

        var next = merged with
        {
            Title = nextTitle,
            Description = nextDescription,
            BlockedBy = nextBlockedBy,
        };

        var dedupeKey = IssueDedupeKey("update", next.Id, next.UpdatedAt);
        next = next with { SeenEventKeys = LinearTwinSupport.RecordEventKey(next.SeenEventKeys, dedupeKey) };

        await Save(next, BuildUpdatedSignal(next, organizationId: null)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task Assign(string? userOrAgent, CancellationToken ct = default)
    {
        RequireSameBrain();
        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var targetAssignee = string.IsNullOrWhiteSpace(userOrAgent) ? null : userOrAgent.Trim();

        LinearIssueState? remote = null;
        if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
        {
            remote = await Brain.Get<ILinearInbound>(connId)
                .AssignIssue(current.Identifier, targetAssignee, ct)
                .ConfigureAwait(true);
        }

        var now = Context.Time.GetUtcNow();
        var next = MergeRemote(current, remote, now) with
        {
            Assignee = remote is not null ? remote.Assignee : targetAssignee,
        };
        var dedupeKey = IssueDedupeKey("update", next.Id, next.UpdatedAt);
        next = next with { SeenEventKeys = LinearTwinSupport.RecordEventKey(next.SeenEventKeys, dedupeKey) };

        await Save(next, BuildUpdatedSignal(next, organizationId: null)).ConfigureAwait(true);
        await NotifyAggregatesAsync(next, ct).ConfigureAwait(true);
    }

    public async Task Comment(string markdown, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(markdown);

        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        LinearCommentEntry? remoteComment = null;
        if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
        {
            remoteComment = await Brain.Get<ILinearInbound>(connId)
                .CreateComment(current.Identifier, markdown, ct)
                .ConfigureAwait(true);
        }

        var now = Context.Time.GetUtcNow();
        var entry = remoteComment ?? new LinearCommentEntry
        {
            Id = $"cmt-{Guid.NewGuid():N}",
            Author = Context.Caller?.For?.Account ?? "app",
            Body = markdown,
            Url = current.Url,
            CreatedAt = now,
        };

        var commentKey = CommentDedupeKey(entry.Id);
        if (LinearTwinSupport.HasSeen(current.SeenEventKeys, commentKey))
        {
            return;
        }

        var next = current with
        {
            Comments = UpsertComment(current.Comments, entry),
            UpdatedAt = entry.CreatedAt > current.UpdatedAt ? entry.CreatedAt : now,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, commentKey),
        };

        var signal = new LinearCommentAdded(
            entry.Id,
            next.Id,
            next.Identifier,
            entry.Author,
            LinearTwinSupport.SubjectOf(null, next.Id),
            entry.Url);

        await Save(next, signal).ConfigureAwait(true);
    }

    public Task SeedFromTeam(LinearIssueState state, string dedupeKey, string? organizationId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        RequireCallerAllowed();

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

        if (alreadyCreated)
        {
            return Store(next);
        }

        var signals = BuildIssueChangeSignals(next, organizationId ?? "", isNew: true, previousStatus: next.Status, hadPrior: false);
        return Save(next, signals);
    }

    public Task ApplyWebhookEvent(LinearWebhookEvent receipt, string organizationId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        RequireCallerAllowed();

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

            var commentKey = CommentDedupeKey(commentId);
            if (LinearTwinSupport.HasSeen(current.SeenEventKeys, commentKey))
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

            var nextCommentState = current with
            {
                Id = string.IsNullOrWhiteSpace(base.State.Id) ? commentedIssueId : current.Id,
                Comments = UpsertComment(current.Comments, entry),
                SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, commentKey),
            };

            var signal = new LinearCommentAdded(
                commentId,
                commentedIssueId,
                nextCommentState.Identifier,
                entry.Author,
                LinearTwinSupport.SubjectOf(organizationId, commentedIssueId),
                receipt.Url ?? "");

            return Save(nextCommentState, signal);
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
        var nextStatus = !string.IsNullOrWhiteSpace(receipt.State) ? receipt.State! : current.Status;
        var nextIssue = current with
        {
            Id = issueId,
            Identifier = !string.IsNullOrWhiteSpace(receipt.Identifier) ? LinearKeys.NormalizeIssueKey(receipt.Identifier!) : current.Identifier,
            Title = receipt.Title ?? current.Title,
            Description = receipt.Description ?? current.Description,
            Url = receipt.Url ?? current.Url,
            Status = nextStatus,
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
        RequireCallerAllowed();

        var existingKnown = !string.IsNullOrEmpty(base.State.Id);
        var action = isNew ? "create" : "update";
        var dedupeKey = IssueDedupeKey(action, snapshot.Id, snapshot.UpdatedAt);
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

        if (!emitSignal)
        {
            return Store(next);
        }

        var signals = BuildIssueChangeSignals(next, organizationId, isNew, previousStatus, existingKnown);
        return Save(next, signals);
    }

    public Task ApplySyncedComment(LinearCommentEntry comment, string organizationId, bool emitSignal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        RequireCallerAllowed();

        var current = EnsureIdentity(base.State, EffectiveIdentifier());
        var commentKey = CommentDedupeKey(comment.Id);
        if (LinearTwinSupport.HasSeen(current.SeenEventKeys, commentKey))
        {
            return Task.CompletedTask;
        }

        var next = current with
        {
            Comments = UpsertComment(current.Comments, comment),
            SeenEventKeys = LinearTwinSupport.RecordEventKey(current.SeenEventKeys, commentKey),
        };

        if (!emitSignal)
        {
            return Store(next);
        }

        var signal = new LinearCommentAdded(
            comment.Id,
            next.Id,
            next.Identifier,
            comment.Author,
            LinearTwinSupport.SubjectOf(organizationId, next.Id),
            comment.Url);

        return Save(next, signal);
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
                    next.Id,
                    next.Identifier,
                    next.Title,
                    next.Url,
                    next.Status,
                    next.Priority,
                    next.Assignee,
                    next.Team,
                    next.Project,
                    next.Milestone,
                    next.Labels,
                    next.Blocks,
                    next.BlockedBy,
                    subject,
                    version),
            ];
        }

        if (hadPrior && !string.Equals(previousStatus, next.Status, StringComparison.OrdinalIgnoreCase))
        {
            return
            [
                new LinearIssueTransitioned(
                    next.Id,
                    next.Identifier,
                    previousStatus,
                    next.Status,
                    next.Title,
                    next.Url,
                    next.Assignee,
                    next.Team,
                    next.Project,
                    next.Milestone,
                    subject,
                    version),
            ];
        }

        return [BuildUpdatedSignal(next, organizationId)];
    }

    private static LinearIssueUpdated BuildUpdatedSignal(LinearIssueState next, string? organizationId, bool removed = false)
        => new(
            next.Id,
            next.Identifier,
            next.Title,
            next.Url,
            next.Status,
            next.Priority,
            next.Assignee,
            next.Team,
            next.Project,
            next.Milestone,
            next.Labels,
            next.Blocks,
            next.BlockedBy,
            removed,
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

    private static LinearIssueState MergeRemote(LinearIssueState current, LinearIssueState? remote, DateTimeOffset now)
    {
        if (remote is null)
        {
            return current with { UpdatedAt = now };
        }

        return current with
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
    }

    private static LinearCommentEntry[] UpsertComment(LinearCommentEntry[] existing, LinearCommentEntry entry)
        => [.. existing.Where(c => !string.Equals(c.Id, entry.Id, StringComparison.Ordinal)).Append(entry).OrderBy(static c => c.CreatedAt)];

    private static string IssueDedupeKey(string action, string issueId, DateTimeOffset updatedAt)
        => $"issue:{action.ToLowerInvariant()}:{issueId}:{updatedAt.ToUnixTimeMilliseconds()}";

    private static string CommentDedupeKey(string commentId)
        => $"comment:{commentId}";

    private static string VersionOf(DateTimeOffset updatedAt)
        => updatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    private void RequireCallerAllowed()
    {
        if (!LinearTwinSupport.IsSameOrModuleCaller(Context.Caller, Id.Brain))
        {
            throw new UnauthorizedAccessException($"Caller may not synchronize Linear issue twin '{Id.Key}'.");
        }
    }
}
