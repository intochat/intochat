using DigitalBrain;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear;

[Neuron(LinearKeys.TeamNeuronType, State = "linear-team")]
internal sealed partial class LinearTeamNeuron(ILogger<LinearTeamNeuron>? logger = null) : Neuron<LinearTeamState>, ILinearTeam, ILinearTeamSync
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearTeamNeuron>.Instance;

    public new async Task<LinearTeamState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var teamKey = EffectiveTeamKey();
        if (base.State.Issues.Length == 0 && string.IsNullOrEmpty(base.State.TeamId)
            && await LinearTwinSupport.QueryFirstConnectedAsync(Brain, Id.Brain, _logger, new(LinearTwinOpKind.ReadTeam, Key: teamKey), static r => r.Team, ct).ConfigureAwait(true) is { } remote)
        {
            return remote with { Key = teamKey };
        }
        return EnsureKey(base.State, teamKey);
    }

    public async Task<LinearIssueSummary> CreateIssue(
        string title, string description = "", string? project = null, string? milestone = null,
        string? parentId = null, int priority = 0, string[]? labels = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var teamKey = EffectiveTeamKey();
        var connId = await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, _logger).ConfigureAwait(true)
            ?? throw new InvalidOperationException("No active Linear connection is configured for this brain.");
        var cleanProject = string.IsNullOrWhiteSpace(project) ? null : project.Trim();
        var cleanMilestone = string.IsNullOrWhiteSpace(milestone) ? null : milestone.Trim();
        var cleanParent = string.IsNullOrWhiteSpace(parentId) ? null : parentId.Trim();
        var cleanLabels = LinearTwinSupport.MergeUnique([], labels, StringComparer.OrdinalIgnoreCase);
        var inbound = Brain.Get<ILinearInbound>(connId);
        var created = NormalizeCreated(await CreateRemoteAsync(inbound, teamKey, title.Trim(), description ?? "", cleanProject, cleanMilestone, cleanParent, priority, cleanLabels, ct).ConfigureAwait(true),
            teamKey, cleanProject, cleanMilestone, cleanParent, cleanLabels);
        var (orgId, orgName) = await ResolveOrgMetadataAsync(inbound, teamKey, ct).ConfigureAwait(true);
        return await PersistAndPropagateCreatedAsync(created, teamKey, orgId, orgName, ct).ConfigureAwait(true);
    }

    public Task RecordIssueSummary(
        LinearIssueSummary summary, string? organizationId = null, string? organizationName = null,
        DateTimeOffset? syncedAt = null, DateTimeOffset? webhookAt = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "team");
        var projectSlugs = summary.Project is { Length: > 0 } slug
            ? LinearTwinSupport.MergeUnique(base.State.ProjectSlugs, [slug], StringComparer.OrdinalIgnoreCase) : base.State.ProjectSlugs;
        return Store(EnsureKey(base.State, EffectiveTeamKey()) with
        {
            OrganizationId = string.IsNullOrWhiteSpace(organizationId) ? base.State.OrganizationId : organizationId,
            OrganizationName = string.IsNullOrWhiteSpace(organizationName) ? base.State.OrganizationName : organizationName,
            Issues = LinearTwinSupport.UpsertSummary(base.State.Issues, summary),
            ProjectSlugs = projectSlugs,
            LastSyncedAt = syncedAt ?? base.State.LastSyncedAt,
            LastWebhookAt = webhookAt ?? base.State.LastWebhookAt,
        });
    }

    public Task RemoveIssueSummary(string issueId, string? identifier = null, DateTimeOffset? webhookAt = null, CancellationToken ct = default)
    {
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "team");
        return Store(EnsureKey(base.State, EffectiveTeamKey()) with { Issues = LinearTwinSupport.RemoveSummary(base.State.Issues, issueId, identifier), LastWebhookAt = webhookAt ?? base.State.LastWebhookAt });
    }

    public Task RecordSyncMetadata(string? organizationId = null, string? organizationName = null, DateTimeOffset? syncedAt = null, DateTimeOffset? webhookAt = null, CancellationToken ct = default)
    {
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "team");
        return Store(EnsureKey(base.State, EffectiveTeamKey()) with
        {
            OrganizationId = string.IsNullOrWhiteSpace(organizationId) ? base.State.OrganizationId : organizationId,
            OrganizationName = string.IsNullOrWhiteSpace(organizationName) ? base.State.OrganizationName : organizationName,
            LastSyncedAt = syncedAt ?? base.State.LastSyncedAt,
            LastWebhookAt = webhookAt ?? base.State.LastWebhookAt,
        });
    }

    private static async Task<LinearIssueState> CreateRemoteAsync(
        ILinearInbound inbound, string teamKey, string cleanTitle, string cleanDesc, string? cleanProject,
        string? cleanMilestone, string? cleanParent, int priority, string[] cleanLabels, CancellationToken ct)
        => (await inbound.Mutate(new(LinearTwinOpKind.CreateIssue, Key: teamKey, TextA: cleanTitle, TextB: cleanDesc, TextC: cleanProject, TextD: cleanMilestone, TextE: cleanParent, Priority: priority, Items: cleanLabels), ct).ConfigureAwait(true)).Issue
            ?? throw new InvalidOperationException($"Linear connection did not return a created issue for team '{teamKey}'.");

    private static LinearIssueState NormalizeCreated(LinearIssueState created, string teamKey, string? project, string? milestone, string? parent, string[] labels)
        => created with
        {
            Identifier = LinearKeys.NormalizeIssueKey(created.Identifier),
            Team = string.IsNullOrWhiteSpace(created.Team) ? teamKey : LinearKeys.NormalizeTeamKey(created.Team!),
            Project = created.Project ?? project,
            Milestone = created.Milestone ?? milestone,
            ParentId = created.ParentId ?? parent,
            Labels = created.Labels.Length > 0 ? created.Labels : labels,
        };

    private async Task<(string OrganizationId, string OrganizationName)> ResolveOrgMetadataAsync(ILinearInbound inbound, string teamKey, CancellationToken ct)
    {
        var orgId = base.State.OrganizationId;
        var orgName = base.State.OrganizationName;
        if (!string.IsNullOrWhiteSpace(orgId)) { return (orgId, orgName); }
        try
        {
            var view = await inbound.ReadConnection(ct).ConfigureAwait(true);
            orgId = view.OrganizationId ?? "";
            if (string.IsNullOrWhiteSpace(orgName) && !string.IsNullOrWhiteSpace(view.Organization)) { orgName = view.Organization!; }
        }
        catch (Exception error) when (error is not OperationCanceledException) { DebugReadMetadataFailed(_logger, error, teamKey); }
        return (orgId, orgName);
    }

    private async Task<LinearIssueSummary> PersistAndPropagateCreatedAsync(LinearIssueState created, string teamKey, string orgId, string orgName, CancellationToken ct)
    {
        var dedupeKey = $"issue:create:{created.Id}:{created.UpdatedAt.ToUnixTimeMilliseconds()}";
        var summary = created.ToSummary();
        var projectSlugs = summary.Project is { Length: > 0 } slug ? LinearTwinSupport.MergeUnique(base.State.ProjectSlugs, [slug], StringComparer.OrdinalIgnoreCase) : base.State.ProjectSlugs;
        await Store(EnsureKey(base.State, teamKey) with
        {
            OrganizationId = orgId,
            OrganizationName = orgName,
            Issues = LinearTwinSupport.UpsertSummary(base.State.Issues, summary),
            ProjectSlugs = projectSlugs,
            SeenEventKeys = LinearTwinSupport.RecordEventKey(base.State.SeenEventKeys, dedupeKey),
        }).ConfigureAwait(true);
        await Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(Id.Brain, created.Identifier)).SeedFromTeam(created, dedupeKey, orgId, ct).ConfigureAwait(true);
        if (summary.Project is { Length: > 0 } projectKey)
        {
            await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, projectKey)).UpsertIssue(summary, ct).ConfigureAwait(true);
        }
        return summary;
    }

    private string EffectiveTeamKey() => LinearKeys.NormalizeTeamKey(string.IsNullOrWhiteSpace(base.State.Key) ? Id.Key : base.State.Key);

    private static LinearTeamState EnsureKey(LinearTeamState state, string teamKey)
        => string.Equals(state.Key, teamKey, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(state.Name)
            ? state : state with { Key = teamKey, Name = string.IsNullOrWhiteSpace(state.Name) ? teamKey : state.Name };

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reading Linear connection metadata while creating issue in team {TeamKey} failed.")]
    private static partial void DebugReadMetadataFailed(ILogger logger, Exception error, string teamKey);
}
