using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin neuron for a Linear team, keyed by team key (e.g. <c>"ENG"</c>).</summary>
[Neuron(LinearKeys.TeamNeuronType, State = "linear-team")]
internal sealed class LinearTeamNeuron : Neuron<LinearTeamState>, ILinearTeam, ILinearTeamSync
{
    public new async Task<LinearTeamState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var teamKey = EffectiveTeamKey();
        if (base.State.Issues.Length == 0 && string.IsNullOrEmpty(base.State.TeamId))
        {
            if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
            {
                try
                {
                    if (await Brain.Get<ILinearInbound>(connId).ReadTeam(teamKey, ct).ConfigureAwait(true) is { } remote)
                    {
                        return remote with { Key = teamKey };
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    GetLogger().LogDebug(error, "Reading remote Linear team {TeamKey} fell back to local state.", teamKey);
                }
            }
        }

        return EnsureKey(base.State, teamKey);
    }

    public async Task<LinearIssueSummary> CreateIssue(
        string title,
        string description = "",
        string? project = null,
        string? milestone = null,
        string? parentId = null,
        int priority = 0,
        string[]? labels = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var teamKey = EffectiveTeamKey();
        var cleanTitle = title.Trim();
        var cleanDesc = description ?? "";
        var cleanProject = string.IsNullOrWhiteSpace(project) ? null : project.Trim();
        var cleanMilestone = string.IsNullOrWhiteSpace(milestone) ? null : milestone.Trim();
        var cleanParent = string.IsNullOrWhiteSpace(parentId) ? null : parentId.Trim();
        var cleanLabels = LinearTwinSupport.MergeUnique([], labels, StringComparer.OrdinalIgnoreCase);

        var connId = await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true)
            ?? throw new InvalidOperationException("No active Linear connection is configured for this brain.");

        var inbound = Brain.Get<ILinearInbound>(connId);
        var created = await inbound
            .CreateIssue(teamKey, cleanTitle, cleanDesc, cleanProject, cleanMilestone, cleanParent, priority, cleanLabels, ct)
            .ConfigureAwait(true)
            ?? throw new InvalidOperationException($"Linear connection did not return a created issue for team '{teamKey}'.");

        created = created with
        {
            Identifier = LinearKeys.NormalizeIssueKey(created.Identifier),
            Team = string.IsNullOrWhiteSpace(created.Team) ? teamKey : LinearKeys.NormalizeTeamKey(created.Team!),
            Project = created.Project ?? cleanProject,
            Milestone = created.Milestone ?? cleanMilestone,
            ParentId = created.ParentId ?? cleanParent,
            Labels = created.Labels.Length > 0 ? created.Labels : cleanLabels,
        };

        var organizationId = base.State.OrganizationId;
        var organizationName = base.State.OrganizationName;
        if (string.IsNullOrWhiteSpace(organizationId))
        {
            try
            {
                var view = await inbound.ReadConnection(ct).ConfigureAwait(true);
                organizationId = view.OrganizationId ?? "";
                if (string.IsNullOrWhiteSpace(organizationName) && !string.IsNullOrWhiteSpace(view.Organization))
                {
                    organizationName = view.Organization!;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                GetLogger().LogDebug(error, "Reading Linear connection metadata while creating issue in team {TeamKey} failed.", teamKey);
            }
        }

        var dedupeKey = $"issue:create:{created.Id}:{created.UpdatedAt.ToUnixTimeMilliseconds()}";
        var summary = created.ToSummary();
        var projectSlugs = summary.Project is { Length: > 0 } slug
            ? LinearTwinSupport.MergeUnique(base.State.ProjectSlugs, [slug], StringComparer.OrdinalIgnoreCase)
            : base.State.ProjectSlugs;

        var nextState = EnsureKey(base.State, teamKey) with
        {
            OrganizationId = organizationId,
            OrganizationName = organizationName,
            Issues = LinearTwinSupport.UpsertSummary(base.State.Issues, summary),
            ProjectSlugs = projectSlugs,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(base.State.SeenEventKeys, dedupeKey),
        };

        await Store(nextState).ConfigureAwait(true);

        await Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(Id.Brain, created.Identifier))
            .SeedFromTeam(created, dedupeKey, organizationId, ct)
            .ConfigureAwait(true);

        if (summary.Project is { Length: > 0 } projectKey)
        {
            await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, projectKey))
                .UpsertIssue(summary, ct)
                .ConfigureAwait(true);
        }

        return summary;
    }

    public Task RecordIssueSummary(
        LinearIssueSummary summary,
        string? organizationId = null,
        string? organizationName = null,
        DateTimeOffset? syncedAt = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        RequireCallerAllowed();

        var teamKey = EffectiveTeamKey();
        var projectSlugs = summary.Project is { Length: > 0 } slug
            ? LinearTwinSupport.MergeUnique(base.State.ProjectSlugs, [slug], StringComparer.OrdinalIgnoreCase)
            : base.State.ProjectSlugs;

        var next = EnsureKey(base.State, teamKey) with
        {
            OrganizationId = string.IsNullOrWhiteSpace(organizationId) ? base.State.OrganizationId : organizationId,
            OrganizationName = string.IsNullOrWhiteSpace(organizationName) ? base.State.OrganizationName : organizationName,
            Issues = LinearTwinSupport.UpsertSummary(base.State.Issues, summary),
            ProjectSlugs = projectSlugs,
            LastSyncedAt = syncedAt ?? base.State.LastSyncedAt,
            LastWebhookAt = webhookAt ?? base.State.LastWebhookAt,
        };
        return Store(next);
    }

    public Task RemoveIssueSummary(string issueId, string? identifier = null, DateTimeOffset? webhookAt = null, CancellationToken ct = default)
    {
        RequireCallerAllowed();
        var next = EnsureKey(base.State, EffectiveTeamKey()) with
        {
            Issues = LinearTwinSupport.RemoveSummary(base.State.Issues, issueId, identifier),
            LastWebhookAt = webhookAt ?? base.State.LastWebhookAt,
        };
        return Store(next);
    }

    public Task RecordSyncMetadata(
        string? organizationId = null,
        string? organizationName = null,
        DateTimeOffset? syncedAt = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default)
    {
        RequireCallerAllowed();
        var next = EnsureKey(base.State, EffectiveTeamKey()) with
        {
            OrganizationId = string.IsNullOrWhiteSpace(organizationId) ? base.State.OrganizationId : organizationId,
            OrganizationName = string.IsNullOrWhiteSpace(organizationName) ? base.State.OrganizationName : organizationName,
            LastSyncedAt = syncedAt ?? base.State.LastSyncedAt,
            LastWebhookAt = webhookAt ?? base.State.LastWebhookAt,
        };
        return Store(next);
    }

    private string EffectiveTeamKey() => LinearKeys.NormalizeTeamKey(string.IsNullOrWhiteSpace(base.State.Key) ? Id.Key : base.State.Key);

    private static LinearTeamState EnsureKey(LinearTeamState state, string teamKey)
        => string.Equals(state.Key, teamKey, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(state.Name)
            ? state
            : state with { Key = teamKey, Name = string.IsNullOrWhiteSpace(state.Name) ? teamKey : state.Name };

    private void RequireCallerAllowed()
    {
        if (!LinearTwinSupport.IsSameOrModuleCaller(Context.Caller, Id.Brain))
        {
            throw new UnauthorizedAccessException($"Caller may not synchronize Linear team twin '{Id.Key}'.");
        }
    }
}
